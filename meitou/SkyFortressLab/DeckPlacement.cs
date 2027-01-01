// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Construction;
using Meitou.Game.Building;
using Meitou.Game.Host;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

// 0.49.1 GhostStand checks room floors and navigation surfaces. A carrier
// floor is only classified later by FloorUnder, once the hit already exists.
// Supply the missing raised surface here, before footprint/grid/tilt/settle.
// Never change world movement picks, town rules or the confirmed plans.
internal static partial class DeckPlacement
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Type Mode=typeof(PlacementCheck).Assembly.GetType("Meitou.Game.Building.BuildMode",true)!;
    internal static readonly MethodInfo Stand=Mode.GetMethod("GhostStand",Instance)!;
    internal static readonly FieldInfo Player=Mode.GetFields(Instance).Single(f=>f.FieldType.FullName=="Meitou.Game.PlayerInterface");
    internal static readonly PropertyInfo Session=Player.FieldType.GetProperty("Session",Instance)!;
    internal static readonly PropertyInfo Picking=Player.FieldType.GetProperty("Picking",Instance)!;
    internal static readonly PropertyInfo Hidden=Picking.PropertyType.GetProperty("CarrierHidden",Instance)!;
    static Action<string>? log;
    internal static RoomPlacement? Rooms;
    static string? lastRecord;
    static int lastLayer;
    static (string Record,PlacementFailure Failure,string? Reason,string? Room,int Floor)? lastVerdict;
    static readonly MethodInfo Evaluate=typeof(PlacementCheck).GetMethod(nameof(PlacementCheck.Evaluate),
        [typeof(PlacementQuery),typeof(string).MakeByRefType()])!;

    internal static void Install(Harmony harmony,Action<string> report)
    {
        log=report;
        InstallSpans(harmony);
        harmony.Patch(Mode.GetMethod("SnapNodeType",BindingFlags.Static|BindingFlags.NonPublic)!,
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(StationNodes)));
        harmony.Patch(Mode.GetMethod("AddFloorNodes",Instance)!,
            prefix:new HarmonyMethod(typeof(DeckPlacement),nameof(HighNodes)));
        harmony.Patch(Mode.GetMethod("SnapToTarget",Instance)!,
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(HighSurface)));
        harmony.Patch(Stand,postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(Resolve)));
        harmony.Patch(typeof(PlacementCheck).GetMethod(nameof(PlacementCheck.Margins))!,
            prefix:new HarmonyMethod(typeof(DeckPlacement),nameof(MeasureTerrain)));
        harmony.Patch(Evaluate,prefix:new HarmonyMethod(typeof(DeckPlacement),nameof(ExcludeSupport)),
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(ReportVerdict)));
        report("Deck placement: GhostStand and PlacementCheck hooks installed");
        InstallAdjustments(harmony);
    }

    static void StationNodes(BuildingBuildData building,ref int? __result)
    {
        if (HighDeck.TypeOf(building.Id) is { } k) __result=k.Link ? SpanKit.First : k.Node;
        if (Hold.Node(building.Id) is { } node) __result=node;
        if (building.Id==Deck.Grate) __result=Deck.GrateNode;
        if (building.Id==Deck.Stair) __result=Deck.StairNode;
        if (building.Id==BallTurret.Id) __result=null;
        if (building.Id==BallTurret.Wing) __result=BallTurret.Node;
    }

    // Treat the level deck like a floor. Terrain foundation adjustments can
    // otherwise push the next frame's ghost beyond FloorUnder's 8-unit reach.
    static bool MeasureTerrain(PlacementQuery q,ref PlacementCheck.VerticalMargins? __result)
    {
        if (!Hold.Ours(q.Carrier) || q.Surface==null) return true;
        __result=null;
        return false;
    }

    // A carrier surface has no room parent. CentreBlock and SiteBlocks thus
    // test the blueprint against the very deck it rests on, even when stowed.
    // Filter this query only. Crew and other mods' predicates still apply.
    static bool ExcludeSupport(ref PlacementQuery q,ref PlacementFailure __result,ref string? refusal)
    {
        if (q.Carrier==null && q.On is { } room && q.Sites.Any(site=>site.Id==room.Building && site.Carrier==Deck.Id))
            q=q with {Carrier=Deck.Id};
        if (HighDeck.TypeOf(q.Building.Id) is { } k)
        {
            refusal=CheckHigh(q,k,q.Sites.FirstOrDefault(IsSupport));
            __result=refusal==null ? PlacementFailure.None : PlacementFailure.RefusedByMod;
            return false;
        }
        if (q.Carrier==Deck.Id && high.Built.Length!=0)
        {
            if (q.On==null && q.Sites.FirstOrDefault(IsSupport) is { } ship)
            {
                var pose=new Deck(ship.Position,ship.Rotation);
                var at=pose.ToLocal(q.Position);
                if (high.Upper(at) && CheckCamp(q,pose,at) is { } reason)
                {
                    refusal=reason;__result=PlacementFailure.RefusedByMod;return false;
                }
            }
            q=q with {Sites=q.Sites.Where(s=>HighDeck.TypeOf(s.Record)==null).ToArray(),
                Queued=q.Queued.Where(g=>HighDeck.TypeOf(g.Building.Id)==null).ToArray()};
        }
        bool grate=q.Building.Id==Deck.Grate;
        if (grate)
        {
            var hull=q.Sites.FirstOrDefault(IsSupport);
            if (q.Carrier!=Deck.Id || !q.Snapped || q.On!=null || hull==null)
                return RefuseGrate(out __result,out refusal);
            var deck=new Deck(hull.Position,hull.Rotation);
            var p=deck.ToLocal(q.Position);
            int cell=Deck.WindowAt(p);
            if (cell<0 || Vector3.DistanceSquared(p,Deck.Windows[cell].Position)>1)
                return RefuseGrate(out __result,out refusal);
            // One flush insert per socket. Touching 8m mesh bounds can
            // overlap after rotation and rounding at large world coordinates.
            bool Occupied(Vector3 pos)=>Deck.WindowAt(deck.ToLocal(pos))==cell;
            if (q.Sites.Any(s=>s.Carrier==Deck.Id && s.Record==Deck.Grate && Occupied(s.Position)) ||
                q.Queued.Any(g=>g.Building.Id==Deck.Grate && Occupied(g.Position)))
            {
                refusal="该格已有格栅或蓝图。";
                __result=PlacementFailure.RefusedByMod;
                return false;
            }
            // QueuedGhost has no carrier ID. Only omit other plans whose
            // origins lie on this main deck, never the ground or other floors.
            bool OnDeck(Vector3 pos)
            {
                var local=deck.ToLocal(pos);
                return Math.Abs(local.Y-16)<1 && Deck.Inside(local.X,local.Z);
            }
            q=q with {Queued=q.Queued.Where(g=>!OnDeck(g.Position)).ToArray()};
        }
        else if (q.Carrier==Deck.Id && q.Queued.Any(g=>g.Building.Id==Deck.Grate))
            q=q with {Queued=q.Queued.Where(g=>g.Building.Id!=Deck.Grate).ToArray()};
        if (q.Building.Id==BallTurret.Id && q.Carrier==Deck.Id)
        {
            var hull=q.Sites.FirstOrDefault(IsSupport);
            if (hull==null || q.On!=null || Math.Abs(q.Position.Y-hull.Position.Y-16)>1)
            {
                refusal="请放在露天主甲板。下层突出平台请选择翼台型。";
                __result=PlacementFailure.RefusedByMod;
                return false;
            }
        }
        if (!Hold.Ours(q.Carrier)) return true;
        if (q.Carrier==Hold.Id && !(Hold.Equipment(q.Building.Id) || q.Building.Id==Hold.Door) ||
            Hold.Node(q.Building.Id)!=null && (q.Building.Id==Hold.Ladder ? q.Carrier!=Deck.Id : q.Carrier!=Hold.Id))
        {
            refusal="请切换到对应楼层并选择专用挂点。";
            __result=PlacementFailure.RefusedByMod;
            return false;
        }
        var layer=q.Carrier;
        // Grates replace flooring, so deck structures and the inserts
        // underneath them must be placeable in either order.
        q=q with {Sites=q.Sites.Where(site=>!IsSupport(site) && (!Hold.Ours(site.Carrier) || site.Carrier==layer) &&
            (site.Carrier!=Deck.Id || !grate && site.Record!=Deck.Grate)).ToArray()};
        return true;
        static bool RefuseGrate(out PlacementFailure result,out string? message)
        {
            message="请对准主甲板上的格栅挂点。";
            result=PlacementFailure.RefusedByMod;
            return false;
        }
        static bool IsSupport(Meitou.Simulation.Construction.BuildingSnapshot site)=>
            site.Record==ShipTown.Hull && site.Carrier==Deck.Id;
    }

    static void ReportVerdict(PlacementQuery q,PlacementFailure __result,string? refusal)
    {
        if (!Hold.Ours(q.Carrier)) return;
        var verdict=(q.Building.Id,__result,refusal,q.On?.Building,q.Floor);
        if (lastVerdict==verdict) return;
        lastVerdict=verdict;
        log?.Invoke($"placement verdict record={q.Building.Id} at={q.Position} room={q.On?.Building} floor={q.Floor} result={__result} reason={refusal} queued={q.Queued.Count}");
    }

    static void Resolve(object __instance,BuildingBuildData building,ref float ____ghostLift,
        (Vector3 Origin,Vector3 Direction) ray,Vector3 terrainHit,
        ref (Vector3 Hit,GhostFloor? On,float? Surface,ObjectSurface? StoodOn) __result)
    {
        if (building.LinksTogether || ray.Direction.Y>=-.0001f) return;
        var player=Player.GetValue(__instance);
        if (player==null || Session.GetValue(player) is not ClientSession session) return;
        var snapshot=session.CurrentSnapshot;
        high=snapshot.Extra<ShipView>()?.Sky ?? HighDeck.Empty;
        if (snapshot.CarrierFloors.Count==0) return;
        var picking=Picking.GetValue(player);
        var hidden=picking==null ? null : Hidden.GetValue(picking) as Func<CarrierId,bool>;

        float limit=Math.Min(Vector3.DistanceSquared(ray.Origin,terrainHit),
            Vector3.DistanceSquared(ray.Origin,__result.Hit));
        if (high.Built.Length!=0 && hidden?.Invoke(Deck.Id)!=true &&
            snapshot.CarrierFloors.FirstOrDefault(f=>f.Carrier==Deck.Id) is { } main &&
            high.Pick(new(main.Position,main.Rotation),ray.Origin,ray.Direction,MathF.Sqrt(limit)+.1f,out _,out var raised))
            limit=Math.Min(limit,(raised+.05f)*(raised+.05f));
        // Native placement loses the room of a stowed house. Respect native
        // picks (including objects), special mount nodes and foreground hits.
        if (HighDeck.TypeOf(building.Id)==null && __result.On==null && __result.StoodOn==null && !building.HasInterior &&
            !building.IsDoor && !building.IsWallGate &&
            building.Id is not (Deck.Grate or Deck.Stair or ShipTown.Hull) &&
            !BallTurret.IsGun(building.Id) && Hold.Node(building.Id)==null && hidden?.Invoke(Deck.Id)!=true &&
            Rooms?.Pick(snapshot,ray.Origin,ray.Direction,MathF.Sqrt(limit)+.01f) is { } room)
        {
            ____ghostLift=0;
            __result=(room.Hit,room.Floor,null,null);
            return;
        }
        int layer=0;
        foreach(var floor in snapshot.CarrierFloors)
        {
            if (HiddenHigh(floor.Height) && high.Levels.Any(l=>l.Height==floor.Height)) continue;
            if (!Hold.Ours(floor.Carrier) || floor.Closed || hidden?.Invoke(floor.Carrier)==true) continue;
            // The ship only rotates around Y. Use the same tick and layers
            // as BuildMode.FloorUnder, including when the simulation is paused.
            float y=floor.Position.Y+floor.Height;
            float t=(y-ray.Origin.Y)/ray.Direction.Y;
            if (!(t>0 && float.IsFinite(t))) continue;
            var hit=(ray.Origin+ray.Direction*t) with {Y=y};
            float d=Vector3.DistanceSquared(ray.Origin,hit);
            if (!(d<limit) || !floor.Holds(hit,.1f)) continue;
            limit=d;
            layer=floor.Height<0 ? -1 : 1;
            // Surface preserves height during grid snap and footprint settling.
            // On would make it a room and give the site a false parent.
            __result=(hit,null,y,null);
        }
        // Discard terrain lift carried over from hovering over land.
        if (layer!=0) ____ghostLift=0;
        if (lastRecord==building.Id && layer==lastLayer) return;
        lastRecord=building.Id;
        lastLayer=layer;
        log?.Invoke($"placement ray record={building.Id} deck={layer} surface={__result.Hit} terrain={terrainHit}");
    }
}
