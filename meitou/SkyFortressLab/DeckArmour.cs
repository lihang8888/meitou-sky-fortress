// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Numerics;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace SkyFortressLab;

// The same finite segment test is used for the firing line and for every
// projectile step, before the engine selects a body. Never change damage.
internal static class DeckArmour
{
    internal readonly record struct Plate(string Name,Vector3 Min,Vector3 Max,Access Opens=Access.None);
    static readonly Plate[] plates=Load();
    internal static readonly Plate[] Solid=[new("deck",new(-520,12,-600),new(520,16,600))];

    // Use exactly the strips drawn by Preview, rebuilding only when a
    // completed grate is added or removed. No invisible cover over an opening.
    internal static Plate[] Skin(int[] openings)=>openings.All(mask=>mask==0) ? Solid :
        [..Preview.SolidRuns(openings).Select(r=>new Plate("deck",
            new(-520+r.Column*80,12,-600+r.Row*80),
            new(-520+(r.Column+r.Count)*80,16,-520+r.Row*80)))];

    static Plate[] Load()
    {
        var all=new List<Plate>();
        void Add(string name,Vector3 centre,Vector3 half,Access opens=Access.None)=>
            all.Add(new(name,centre-half,centre+half,opens));
        // Existing deck slabs and shutters, drawn separately by the rig.
        // sky_hold.skin / floors: exposed rim, liner beneath the gallery,
        // and solid service floors. Leave the bow recesses and grates open.
        Add("liner",new(0,-59,0),new(520,1.5f,600));
        Add("hold",new(0,-49.75f,0),new(300,1.75f,480));
        Add("rim",new(0,14,-615),new(490,2,15));
        Add("rim",new(0,14,615),new(60,2,15));
        Add("gallery",new(0,-53,-728),new(420,5,82));
        foreach(int s in new[]{-1,1})
        {
            Add("rim",new(s*525,14,0),new(5,2,590));
            Add("rim",new(s*375,14,615),new(115,2,15));
            Add("hold",new(s*230,-49.75f,540),new(25,1.75f,60));
            Add("hold",new(s*355,-49.75f,-445),new(55,1.75f,35));
            Add("hold",new(s*390,-49.75f,-542.5f),new(22,1.75f,62.5f));
            // sky_outfit.sponson: stop at the bevel. Standard harpoons
            // fire straight down from u=54, beyond the solid shoe.
            foreach(int d in new[]{-1,1})
            {
                Vector3 At(float x,float y,float u)=>new(s*230+x,-48+y,(d>0 ? 638 : -810)+d*u);
                Add("shoe",At(0,-2.5f,24),new(28,2.5f,24));
                foreach(int side in new[]{-1,1})
                {
                    for(int i=0;i<3;i++)
                    {
                        float h=i==0 ? 8 : i==1 ? 14 : 16;
                        Add("flank",At(side*26,h/2,9+14*i),new(1.25f,h/2,7));
                    }
                    Add("stanchion",At(side*26,8,44),new(1.5f,8.5f,1.5f));
                }
            }
            Add("hatch",new(s*390,-33.5f,-605),new(20,14.5f,1),Hold.Flag(Hold.Door,s));
            Add("passage",new(s*390,-50,-625.5f),new(22,2,20.5f));
        }
        // Armour.csv is also the plate layout for build/sky_outfit.py.
        using var reader=new StreamReader(typeof(DeckArmour).Assembly.GetManifestResourceStream("SkyFortressLab.Armour.csv")!);
        reader.ReadLine();
        while(reader.ReadLine() is { } line)
        {
            var p=line.Split(',');
            float N(int i)=>float.Parse(p[i],CultureInfo.InvariantCulture);
            float x=N(3),y=N(4),z=N(5);
            Vector3 half=new(N(6)/2,N(7)/2,N(8)/2);
            for(int mirror=1;mirror>=-1;mirror-=2)
            {
                if (p[0]=="stern") Add(p[1],new(mirror*x,y,z),half);
                else if (p[0]=="pod")
                    foreach(var seat in BallTurret.Stations)
                    {
                        var pos=seat.Position;
                        Add(p[1],new(pos.X+mirror*x,y,pos.Z>0 ? 638+z : -810-z),half);
                    }
                else throw new InvalidDataException(line);
                if (x==0) break;
            }
        }
        return all.ToArray();
    }

    internal static void Install(Harmony harmony)
    {
        _=plates.Length;
        harmony.Patch(AccessTools.Method(typeof(CombatSystem),"ShotHit"),
            postfix:new HarmonyMethod(typeof(DeckArmour),nameof(Intercept)));
        var flight=typeof(CombatSystem).Assembly.GetType("Meitou.Simulation.Combat.ProjectileFlight",true)!;
        harmony.Patch(AccessTools.Method(flight,"Land"),
            prefix:new HarmonyMethod(typeof(DeckArmour),nameof(Landed)));
    }

    static bool Axis(float p,float v,float lo,float hi,ref float start,ref float end)
    {
        if (Math.Abs(v)<1e-7f) return p>=lo && p<=hi;
        float a=(lo-p)/v,b=(hi-p)/v;
        if (a>b) (a,b)=(b,a);
        start=Math.Max(start,a);
        end=Math.Min(end,b);
        return start<=end;
    }

    static void Test(ReadOnlySpan<Plate> group,Access links,Vector3 p,Vector3 v,
        ref float best,ref string? name,bool any)
    {
        foreach(ref readonly var plate in group)
        {
            if ((plate.Opens&links)!=0) continue;
            float start=0,end=best;
            if (!Axis(p.Y,v.Y,plate.Min.Y,plate.Max.Y,ref start,ref end) ||
                !Axis(p.Z,v.Z,plate.Min.Z,plate.Max.Z,ref start,ref end) ||
                !Axis(p.X,v.X,plate.Min.X,plate.Max.X,ref start,ref end)) continue;
            best=start;
            name=plate.Name;
            if (any) return;
        }
    }

    internal static float First(Deck deck,Access links,Vector3 origin,Vector3 segment,float limit,
        out string? name,Plate[]? skin=null,CabinNavigation.Room[]? rooms=null,bool any=false)
    {
        name=null;
        var off=origin-deck.Position;
        float top=off.Y+Math.Max(0,segment.Y), bottom=off.Y+Math.Min(0,segment.Y);
        if (top< -60.5f || (bottom>16 && rooms is not {Length:>0}) ||
            Math.Abs(off.X)>1400+Math.Abs(segment.X) || Math.Abs(off.Z)>1400+Math.Abs(segment.Z)) return -1;
        var inv=Quaternion.Conjugate(deck.Rotation);
        var p=Vector3.Transform(off,inv);
        var v=Vector3.Transform(segment,inv);
        float best=limit;
        if (bottom<=16)
        {
            // Sensing needs only a blocker. Try the continuous hull liner
            // first and skip the potentially expensive room query on a hit.
            // Projectiles always keep searching for the closest surface.
            Test(plates,links,p,v,ref best,ref name,any);
            if (any && name!=null) return best;
            if (top>=12) Test(skin ?? Solid,links,p,v,ref best,ref name,any);
            if (any && name!=null) return best;
        }
        // A carried house is absent from the static ground environment.
        // Use its baked floors, walls and roofs, never the room bounding
        // box. Clip away foundation triangles below the drawn deck.
        if (rooms is {Length:>0} && top>16 && best>0)
        {
            float start=0,end=best;
            if (Axis(p.Y,v.Y,16,top,ref start,ref end) && end>start)
            {
                float length=v.Length();
                if (length>.001f)
                {
                    var dir=v/length;
                    var eye=p+v*start+CabinNavigation.Offset;
                    foreach(var room in rooms)
                    {
                        float lo=0,hi=end-start;
                        if (room.Volume.Footprint.Length>=3 &&
                            (!Axis(eye.X,v.X,room.BoundsMin.X,room.BoundsMax.X,ref lo,ref hi) ||
                             !Axis(eye.Z,v.Z,room.BoundsMin.Y,room.BoundsMax.Y,ref lo,ref hi))) continue;
                        if (room.Floors?.FirstHit(eye,dir,(end-start)*length) is not { } dist) continue;
                        best=end=start+dist/length;
                        name="house";
                        if (any) return best;
                    }
                }
            }
        }
        return name==null ? -1 : best;
    }

    static void Intercept(World world,Vector3 from,Vector3 seg,ref bool building,ref float __result)
    {
        if (__result==0 || world.SystemOf<Flight>()?.Armour is not { } ship) return;
        var hit=First(ship.Deck,ship.Links,from,seg,__result<0 ? 1 : Math.Min(1,__result),out _,ship.Skin,ship.Rooms);
        if (hit<0 || __result>=0 && hit>=__result) return;
        __result=hit;
        building=true;
    }

    // Count actual impacts only. Aiming probes can also call ShotHit.
    static void Landed(World world,Vector3 at,bool building)
    {
        if (!building || world.SystemOf<Flight>() is not {Armour:{ } ship} flight) return;
        var p=ship.Deck.ToLocal(at);
        const float eps=.05f;
        foreach(ref readonly var plate in ship.Skin.AsSpan())
        {
            if (Vector3.DistanceSquared(p,Vector3.Clamp(p,plate.Min,plate.Max))>eps*eps) continue;
            flight.ArmourContact(world.Tick,plate.Name,p);
            return;
        }
        foreach(ref readonly var plate in plates.AsSpan())
        {
            if ((plate.Opens&ship.Links)!=0 ||
                Vector3.DistanceSquared(p,Vector3.Clamp(p,plate.Min,plate.Max))>eps*eps) continue;
            flight.ArmourContact(world.Tick,plate.Name,p);
            break;
        }
    }
}

public sealed partial class Flight
{
    internal (Deck Deck,Access Links,DeckArmour.Plate[] Skin,CabinNavigation.Room[]? Rooms)? Armour=>
        active ? (helm.Pose,town.Routes.Links,town.ArmourSkin,Cabins?.Rooms) : null;
    long nextContact;
    int contacts;
    internal void ArmourContact(long tick,string panel,Vector3 at)
    {
        contacts++;
        if (tick<nextContact) return;
        log?.Invoke($"tick={tick} ship armour panel={panel} local={at} contacts={contacts}");
        nextContact=tick+90;
    }
}
