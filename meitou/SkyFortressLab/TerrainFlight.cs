// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

internal sealed partial class Helm
{
    // All references are world heights. A ridge can never be added to the
    // previous tick's altitude or change either of the pilot's saved settings.
    float filteredGround,previewTime,leadFloor,leadGround,retainedFloor,terrainSpeed=MaxThrottle;
    internal bool TerrainHold {get;private set;}

    void ResetTerrain(float ground)
    {
        filteredGround=ground;
        previewTime=0;
        retainedFloor=leadFloor=leadGround=float.MinValue;
        terrainSpeed=MaxThrottle;
    }

    float FlightLevel(World w,Vector3 next,float yaw,float ground,float top,float dt)
    {
        if (speed==0 || Math.Abs(speed)<1 && throttle==0 && target==null)
        {
            ResetTerrain(ground);
            return Follow ? ground+Altitude : FixedY;
        }
        if ((previewTime-=dt)<=0)
        {
            previewTime=.24f;
            Survey(w,next,yaw);
        }
        // A crest can sit between sample rows. Release its clearance
        // continuously between surveys as the stern crosses it.
        retainedFloor=Math.Max(Math.Max(leadFloor,top+TravelClearance),retainedFloor-15*dt);

        // Follow the trend. Rise before a slope, coast across a hollow and
        // only resume descent once the lower terrain persists.
        float reference=Math.Max(ground,leadGround);
        float delta=reference-filteredGround;
        if (Math.Abs(delta)>4)
            filteredGround+=delta*Math.Min(1,dt/(delta>0 ? .8f : 3f));
        float nominal=Follow ? filteredGround+Altitude : FixedY;
        return Math.Max(nominal,retainedFloor);
    }

    float TravelClearance=>Math.Clamp(Altitude,Dock,Dock+25);

    void Survey(World w,Vector3 next,float yaw)
    {
        leadFloor=leadGround=float.MinValue;
        terrainSpeed=MaxThrottle;
        var direction=Vector2.Normalize(velocity);
        float pace=Math.Max(40,Math.Abs(speed));
        float remaining=target is { } goal ? Vector2.Distance(goal,new(next.X,next.Z)) : float.MaxValue;
        ReadOnlySpan<float> times=[1,2,4,6,9,12];
        foreach (float seconds in times)
        {
            float distance=Math.Min(remaining,pace*seconds);
            float t=distance/pace;
            var at=next+new Vector3(direction.X,0,direction.Y)*distance;
            if (Math.Max(Math.Abs(at.X),Math.Abs(at.Z))>Edge) break;
            float angle=yaw+Math.Clamp(yawRate*t,-Math.Abs(Wrap(heading-yaw)),Math.Abs(Wrap(heading-yaw)));
            float centre=Ground(w,at),peak=Highest(w,at,angle);
            float floor=peak+TravelClearance;
            if (!float.IsFinite(centre+floor)) break;
            // Reserve part of the 48 dm/s climb rate for acceleration and
            // course changes. Far hills matter only if they need a head start.
            leadGround=Math.Max(leadGround,centre-30*t);
            leadFloor=Math.Max(leadFloor,floor-28*Math.Max(0,t-2));
            float gap=floor-Position.Y;
            if (gap>20)
            {
                float time=gap/38+1+Math.Max(0,-liftRate)/60;
                terrainSpeed=Math.Min(terrainSpeed,Math.Max(12,distance/time));
            }
            if (distance>=remaining) break;
        }
    }
}
