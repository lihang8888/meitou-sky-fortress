// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

// A shot energises a per-mount motor. Integrate the speed envelope, not
// the frame delta: pausing, skipping a render or changing game speed then
// gives the same phase. Keep the stopped phase until the next shot.
internal readonly record struct BarrelDrive(string Site,long Tick,float Phase,float Speed)
{
    const float Rate=MathF.Tau*1.1f, Rise=.28f, Hold=.62f, Coast=1.15f;

    internal (float Angle,float Velocity) At(double tick,float seconds)
    {
        float t=Math.Clamp((float)(tick-Tick)*seconds,0,Hold+Coast);
        float run=Math.Min(t,Hold);
        float ramp=Math.Min(run,(1-Speed)*Rise);
        float angle=Phase+Rate*(ramp*(Speed+.5f*ramp/Rise)+run-ramp);
        float brake=t-run;
        angle+=Rate*brake*(1-.5f*brake/Coast);
        return (angle,Math.Clamp(Speed+run/Rise,0,1)*Math.Max(0,1-brake/Coast));
    }

    internal BarrelDrive Fire(long tick,float seconds)
    {
        var (angle,speed)=At(tick,seconds);
        return new(Site,tick,angle%MathF.Tau,speed);
    }

    internal static Matrix4x4 Cradle(string record,Matrix4x4 mount,float[]? angles)
    {
        float yaw=angles is {Length:>0} ? angles[0] : 0;
        float pitch=angles is {Length:>1} ? angles[1] : 0;
        return Matrix4x4.CreateRotationX(pitch)*Matrix4x4.CreateRotationY(yaw)*
            Matrix4x4.CreateTranslation(0,-BallTurret.Depth(record),0)*mount;
    }

    internal static Matrix4x4 Rotor(string record,Matrix4x4 mount,float[]? angles,float phase)=>
        Matrix4x4.CreateRotationZ(phase)*Cradle(record,mount,angles);
}

public sealed partial class Flight
{
    // Published arrays are immutable. Only replace them on fire or removal.
    BarrelDrive[] barrels=[];
    internal void Fired(World world,string site)
    {
        int i=0;
        while (i<barrels.Length && barrels[i].Site!=site) i++;
        var copy=new BarrelDrive[Math.Max(i+1,barrels.Length)];
        barrels.CopyTo(copy,0);
        copy[i]=i==barrels.Length ? new(site,world.Tick,0,0) : barrels[i].Fire(world.Tick,world.TickSeconds);
        barrels=copy;
    }

    string[]? barrelSites;
    BarrelDrive[] PublishBarrels()
    {
        if (!ReferenceEquals(barrelSites,town.GunSites))
        {
            barrelSites=town.GunSites;
            if (barrels.Length>0) barrels=Array.FindAll(barrels,b=>barrelSites.Contains(b.Site));
        }
        return barrels;
    }
}
