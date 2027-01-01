// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Game.Building;
using Meitou.Game.Host;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;
using Ray=(System.Numerics.Vector3 Origin,System.Numerics.Vector3 Direction);

namespace SkyFortressLab;

// A mount's construction footprint is deliberately small. Keep the larger
// selection surface local to left-click selection and the blueprint editor.
// The shared site cache also serves movement, use orders and visibility.
internal static class DeckSelection
{
    static readonly Type Mode=DeckPlacement.Stand.DeclaringType!;
    static readonly Type Player=DeckPlacement.Player.FieldType;
    static readonly MethodInfo Obscured=AccessTools.Method(Player,"ObscuredOwn");
    static readonly ConditionalWeakTable<object,Func<Ray,float,bool>> occlusion=new();
    static ShipView? current;
    static Deck rendered;

    internal static void Observe(ShipView? view,Deck pose)
    {
        current=view;
        rendered=pose;
    }

    internal static void Install(Harmony harmony)
    {
        var selection=AccessTools.PropertyGetter(Player,"BuildingSelection").ReturnType;
        harmony.Patch(AccessTools.Method(selection,"PickBuildingAt"),
            transpiler:new HarmonyMethod(typeof(DeckSelection),nameof(IncludeDeck)));
        harmony.Patch(AccessTools.Method(Mode,"StandsIn"),
            postfix:new HarmonyMethod(typeof(DeckSelection),nameof(OnDeck)));
        harmony.Patch(AccessTools.Method(Mode,"QueuedRayT"),
            prefix:new HarmonyMethod(typeof(DeckSelection),nameof(Queued)));
        var furniture=AccessTools.PropertyGetter(Player,"Furniture").ReturnType;
        harmony.Patch(AccessTools.Method(furniture,"SiteAboveViewedFloor"),
            postfix:new HarmonyMethod(typeof(DeckSelection),nameof(CutLevel)));
    }

    // Insert before the host converts the nearest site to its own selection
    // (instance id, owner, native construction/dismantle panel and outline).
    static IEnumerable<CodeInstruction> IncludeDeck(IEnumerable<CodeInstruction> code,MethodBase original)
    {
        var player=AccessTools.GetDeclaredFields(original.DeclaringType).Single(f=>f.FieldType==Player);
        var native=AccessTools.Method(Mode,"PickSiteAt");
        var ray=original.GetMethodBody()!.LocalVariables.First(v=>v.LocalType==typeof(Ray));
        bool found=false;
        foreach(var op in code)
        {
            yield return op;
            if (!op.Calls(native)) continue;
            found=true;
            yield return new(OpCodes.Ldarg_0);
            yield return new(OpCodes.Ldfld,player);
            yield return CodeInstruction.LoadLocal(ray.LocalIndex);
            yield return new(OpCodes.Call,AccessTools.Method(typeof(DeckSelection),nameof(Select)));
        }
        if (!found) throw new MissingMethodException("BuildingSelection.PickBuildingAt no longer calls PickSiteAt");
    }

    internal static bool Hidden(BuildingSnapshot site,HighDeck sky)=>
        DeckPlacement.Roof<HighDeck.Top && site.Carrier==Deck.Id &&
        (HighDeck.TypeOf(site.Record) is { } k ? DeckPlacement.HiddenHigh(site.CarriedAt.Y+Math.Max(0,k.Rise)) :
         site.Parent==null && DeckPlacement.HiddenHigh(site.CarriedAt.Y) && sky.Upper(site.CarriedAt));

    // Keep genuine native hits on furniture and other mods' facilities
    // ahead of the carrier's enclosing prism. No change to real parents.
    static void OnDeck(BuildingSnapshot child,BuildingSnapshot building,ref bool __result)
    {
        if (!__result && building.Record==ShipTown.Hull && building.Carrier==Deck.Id &&
            child.Carrier==Deck.Id && child.Record!=ShipTown.Hull && !child.Destroyed && !child.Hibernated)
            __result=true;
    }

    static void CutLevel(BuildingSnapshot site,ref bool __result)
    {
        if (!__result && DeckPlacement.Roof<HighDeck.Top && current is { } view)
            __result=Hidden(site,view.Sky);
    }

    static (BuildingSnapshot Site,float T)? Select((BuildingSnapshot Site,float T)? native,object player,Ray ray)
    {
        if (DeckPlacement.Session.GetValue(player) is not ClientSession session) return native;
        var snapshot=session.CurrentSnapshot;
        if (snapshot.Extra<ShipView>() is not { } ship ||
            snapshot.CarrierFloors.FirstOrDefault(f=>f.Carrier==Deck.Id) is not { } floor) return native;
        var deck=ReferenceEquals(ship,current) ? rendered : new Deck(floor.Position,floor.Rotation);
        var picking=DeckPlacement.Picking.GetValue(player);
        var hide=picking==null ? null : DeckPlacement.Hidden.GetValue(picking) as Func<CarrierId,bool>;
        var result=Nearest(snapshot,deck,ship.Sky,ray,native,hide?.Invoke(Deck.Id)==true,hide?.Invoke(Hold.Id)==true);
        if (result is not { } hit || hit.Site.Id==native?.Site.Id) return result;
        var blocked=occlusion.GetValue(player,static ui=>Obscured.CreateDelegate<Func<Ray,float,bool>>(ui));
        return blocked(ray,hit.T) ? native : result;
    }

    internal static (BuildingSnapshot Site,float T)? Nearest(WorldSnapshot snapshot,Deck deck,HighDeck sky,
        Ray ray,(BuildingSnapshot Site,float T)? native,bool hideDeck,bool hideHold)
    {
        if (native is { } first && Hidden(first.Site,sky)) native=null;
        // The hull placement prism includes the whole stern opening. It
        // remains selectable on bare deck, but cannot win over a visible
        // fitting. ObscuredOwn still tests the real foreground geometry.
        var best=native?.Site.Record==ShipTown.Hull ? float.PositiveInfinity : native?.T ?? float.PositiveInfinity;
        var origin=deck.ToLocal(ray.Origin);
        var dir=Vector3.Transform(ray.Direction,Quaternion.Conjugate(deck.Rotation));
        foreach(var site in snapshot.Buildings)
        {
            if (site.Destroyed || site.Hibernated || !Hold.Ours(site.Carrier) ||
                (site.Carrier==Deck.Id ? hideDeck : hideHold) || Hidden(site,sky) || !Special(site.Record)) continue;
            var inv=Quaternion.Conjugate(site.CarriedTurn);
            var hit=Hit(site.Record,Vector3.Transform(origin-site.CarriedAt,inv),Vector3.Transform(dir,inv),site.Complete);
            if (hit is not { } t || t>=best-.05f) continue;
            native=(site,t);
            best=t;
        }
        return native;
    }

    static bool Special(string record)=>record is Deck.Stair or Hold.Ladder or Hold.Door or Deck.Grate
        or ShipTown.Tap or ShipTown.OilInlet || BallTurret.IsGun(record) || HighDeck.TypeOf(record)!=null;

    static bool Queued(QueuedGhost ghost,Ray ray,ref float? __result)
    {
        if (!Special(ghost.Building.Id)) return true;
        var inv=Quaternion.Conjugate(ghost.Rotation);
        __result=Hit(ghost.Building.Id,Vector3.Transform(ray.Origin-ghost.Position,inv),
            Vector3.Transform(ray.Direction,inv),false);
        return false;
    }

    // Distances are in the site's local frame. Clip against the slope itself
    // so that the empty air above and below a stair stays selectable.
    internal static float? Hit(string record,Vector3 p,Vector3 d,bool complete)
    {
        float best=float.PositiveInfinity;
        void Panel(float half,float z0,float z1,float y0,float y1,float bottom,float top,bool octagon=false)
        {
            float lo=0,hi=best;
            bool Clip(float at,float speed,float min,float max)
            {
                if (Math.Abs(speed)<1e-6f) return at>=min && at<=max;
                float a=(min-at)/speed,b=(max-at)/speed;
                lo=Math.Max(lo,Math.Min(a,b));
                hi=Math.Min(hi,Math.Max(a,b));
                return lo<=hi;
            }
            if (!Clip(p.X,d.X,-half,half) || !Clip(p.Z,d.Z,z0,z1)) return;
            float slope=(y1-y0)/(z1-z0);
            if (!Clip(p.Y-y0-slope*(p.Z-z0),d.Y-slope*d.Z,bottom,top)) return;
            float z=p.Z-(z0+z1)*.5f;
            if (octagon && (!Clip(p.X+z,d.X+d.Z,-90,90) || !Clip(p.X-z,d.X-d.Z,-90,90))) return;
            if (lo>0) best=lo;
        }
        if (HighDeck.TypeOf(record) is { } k)
        {
            float lip=HighDeck.Inset+k.Run;
            if (k.Link)
            {
                float shear=(float)k.Shift/k.Run;
                p.X-=(p.Z-HighDeck.Inset)*shear;
                d.X-=d.Z*shear;
                // Select either actual handrail without filling the open air
                // between them or extending the hit into the next floor.
                float centre=p.X;
                p.X=centre-14;
                Panel(1.25f,HighDeck.Inset,lip,0,0,0,11);
                p.X=centre+14;
                Panel(1.25f,HighDeck.Inset,lip,0,0,0,11);
                p.X=centre;
            }
            if (k.Run>0) Panel(15,HighDeck.Inset,lip,0,k.Rise,-3,1);
            if (!k.Bare) Panel(k.Width*.5f,lip,lip+k.Length,k.Rise,k.Rise,-4,0,k.Octagon);
        }
        else if (record==Deck.Stair)
        {
            Panel(20,-64,-8,0,0,-3,0);
            Panel(20,-154,-64,-64,0,-3,1);
        }
        else if (record==Hold.Ladder)
        {
            Panel(10,-15,15,0,0,-3,0);
            Panel(10,12,16,0,0,0,14);
            if (complete)
            {
                Panel(10,-115,-15,-64,0,-3,1);
                Panel(10,-146,-115,-64,-64,-3,0);
            }
        }
        else if (record==Hold.Door) Panel(21,-3,3,0,0,0,33);
        else if (record==Deck.Grate) Panel(38.5f,-38.5f,38.5f,0,0,-1,1);
        else if (record==ShipTown.Tap) Panel(5.5f,-5,5,0,0,0,16.4f);
        else if (record==ShipTown.OilInlet) Panel(7.5f,-5.5f,5.5f,0,0,0,16);
        else if (BallTurret.IsGun(record)) Panel(8,-3,7,0,0,0,14);
        return float.IsFinite(best) ? best : null;
    }
}
