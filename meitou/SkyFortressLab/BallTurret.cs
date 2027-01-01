// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Combat;

namespace SkyFortressLab;

internal static class BallTurret
{
    internal const string Id="100110-SkyFortressLab.mod", Ring="100112-SkyFortressLab.mod",
        Globe="100113-SkyFortressLab.mod", Wing="100115-SkyFortressLab.mod", WingRing="100116-SkyFortressLab.mod";
    internal static bool IsGun(string record)=>record is Id or Wing;
    internal static float Depth(string record)=>record==Wing ? 38 : Drop;
    internal const int Node=100110;
    // The operator stays at deck +16. The trunnions sit at hull -115.
    // Even the muzzle at full depression stays above the keel (-132.3).
    internal const float Drop=131, Barrel=16.8f;
    internal static readonly FloorNode[] Stations=
        (from end in new[]{1,-1} from x in new[]{-230,230}
         select new FloorNode(Node,new(x,-48,end>0 ? 678 : -850),end>0 ? 0 : MathF.PI)).ToArray();

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        // 0.59 also calls Turn directly with a full mount orientation.
        var methods=typeof(TurretRig).GetMethods().Where(m=>m.Name==nameof(TurretRig.Turn) &&
            m.ReturnType==typeof(float) && m.GetParameters().Select(p=>p.ParameterType).ToArray() is
            [var parts,var angles,var position,var orientation,var scale,var aim,var step] &&
            parts==typeof(IReadOnlyList<TurretPart>) && angles==typeof(float[]) && position==typeof(Vector3) &&
            (orientation==typeof(float) || orientation==typeof(Quaternion)) && scale==typeof(float) &&
            aim==typeof(Vector3) && step==typeof(float)).ToArray();
        if (methods.Length==0) throw new MissingMethodException("TurretRig.Turn");
        foreach (var method in methods)
            harmony.Patch(method,prefix:new HarmonyLib.HarmonyMethod(typeof(BallTurret),
                method.GetParameters()[3].ParameterType==typeof(float) ? nameof(Traverse) : nameof(Orient)));
    }

    // Only our concentric pair of joints supports these two equivalent
    // Euler poses. Leave the host in charge of aim lead, speed, ammunition,
    // steady time, obstruction, spread and the final projectile.
    static bool Traverse(IReadOnlyList<TurretPart> parts,float[] angles,Vector3 position,
        float yaw,float scale,Vector3 aim,float step,ref float __result)
        =>Orient(parts,angles,position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw),scale,aim,step,ref __result);

    static bool Orient(IReadOnlyList<TurretPart> parts,float[] angles,Vector3 position,
        Quaternion rotation,float scale,Vector3 aim,float step,ref float __result)
    {
        if (parts.Count!=2 || parts[0].Id is not (Ring or WingRing) || parts[1].Id!=Globe) return true;
        var to=Vector3.Transform(aim-position,Quaternion.Conjugate(rotation))-parts[0].Offset*scale;
        __result=Track(angles,to,step);
        return false;
    }

    static float Wrap(float x)=>MathF.IEEERemainder(x,MathF.Tau);

    internal static float Track(float[] angles,Vector3 to,float step)
    {
        // Block the upper half including explicit attack orders. The
        // barrel may never fire into the ship or through its own muzzle.
        if (to.Y>=0 || !(to.LengthSquared()>Barrel*Barrel) || !(step>0)) return 180;
        var target=Vector3.Normalize(to);
        float a=angles[0], b=angles[1];
        var forward=new Vector3(MathF.Sin(a)*MathF.Cos(b),-MathF.Sin(b),MathF.Cos(a)*MathF.Cos(b));
        float dot=Math.Clamp(Vector3.Dot(forward,target),-1,1);
        Vector3 tangent=target-dot*forward;
        float error=MathF.Atan2(tangent.Length(),dot);
        var next=target;
        if (error>step)
        {
            // Opposite horizontal bearings take the arc under the ship.
            if (tangent.LengthSquared()<1e-10f) tangent=-Vector3.UnitY;
            next=MathF.Cos(step)*forward+MathF.Sin(step)*Vector3.Normalize(tangent);
        }
        float flat=MathF.Sqrt(next.X*next.X+next.Z*next.Z);
        float az=flat<1e-6f ? a : MathF.Atan2(next.X,next.Z);
        float pitch=MathF.Atan2(-next.Y,flat);
        // Crossing straight down, let pitch pass through 90 degrees instead
        // of making the hinge spin 180 degrees to keep pitch below 90.
        if (MathF.Abs(Wrap(az-a))>MathF.PI/2)
        {
            az+=MathF.PI;
            pitch=MathF.PI-pitch;
        }
        angles[0]=Wrap(az);
        angles[1]=pitch;
        // The host tests this value after the joint update. At low altitude
        // even one tick of ordinary target motion can exceed one degree.
        return MathF.Max(0,error-step)*(180/MathF.PI);
    }
}

public sealed partial class Flight : ITargetScoreFilter
{
    public float Score(World world,in TargetScoreAsk ask)
    {
        if (ask.Kind is TargetChoiceKind.Look or TargetChoiceKind.Assault && Screened(world,ask.Chooser,ask.Target)) return 0;
        if (ask.Kind!=TargetChoiceKind.Turret ||
            world.Characters.Cold(ask.Chooser.Slot)?.Gunning is not { } key ||
            world.Buildings.Find(key) is not { } site || !BallTurret.IsGun(site.Record)) return ask.Score;
        // Keep the auto picker from holding a target on the deck above.
        var to=world.Characters.Previous[ask.Target.Slot].Position-site.Position+Vector3.UnitY*BallTurret.Depth(site.Record);
        return to.Y < -16 && to.LengthSquared()>BallTurret.Barrel*BallTurret.Barrel ? ask.Score : 0;
    }
}
