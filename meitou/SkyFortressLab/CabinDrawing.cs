// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using System.Reflection;
using Meitou.Game.Host;
using Meitou.Game.Rendering.Objects;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Locks;

namespace SkyFortressLab;

// The host filters even moving interiors by placement id. Keep a complete
// layout for the life of the site and change only the host's floor table.
internal static class CabinDrawing
{
    [ThreadStatic] static WorldSnapshot? frame;
    [ThreadStatic] static string? current;
    [ThreadStatic] static Dictionary<string,int>? pickFloors;
    [ThreadStatic] static string[]? abovePassage;

    // A lower hit was already checked against the deck surface and the
    // open hatch by Hold.Pick. Ignore only our upper rooms for this ray.
    internal static bool PassageBlocked(UiPickContext pick,float t,string[] houses)
    {
        var previous=abovePassage;
        abovePassage=houses;
        try { return pick.Obscured(t); }
        finally { abovePassage=previous; }
    }
    static readonly Type View=typeof(ModMeshes).Assembly.GetType("Meitou.Game.Host.WorldSync.InteriorView",true)!;
    static readonly FieldInfo Host=AccessTools.Field(View,"<host>P");
    static readonly MethodInfo Hidden=AccessTools.Method(View,"HiddenCarriersOf");
    static readonly FieldInfo Session=AccessTools.Field(Host.FieldType,"Session");

    public static void Install(Harmony harmony)
    {
        ShipFloors.Install(harmony,View);
        var layout=typeof(WorldObjectLayout).GetMethods().Single(m=>m.Name=="Building" && m.GetParameters().Length==8);
        var host=typeof(ModMeshes).Assembly.GetType("Meitou.Modding.ModMeshHost",true)!;
        harmony.Patch(layout,prefix:new HarmonyMethod(typeof(CabinDrawing),nameof(Interior)),
            postfix:new HarmonyMethod(typeof(CabinDrawing),nameof(BindHouse)));
        harmony.Patch(AccessTools.Method(View,"ShowViewedFloor"),
            postfix:new HarmonyMethod(typeof(CabinDrawing),nameof(ShowShip)));
        harmony.Patch(AccessTools.Method(typeof(WorldObjectRenderer),"ShownInteriorHit"),
            transpiler:new HarmonyMethod(typeof(CabinDrawing),nameof(FilterPick)));
        var furniture=typeof(ModMeshes).Assembly.GetType("Meitou.Game.Ui.FurnitureUse",true)!;
        harmony.Patch(AccessTools.Method(furniture,"PickDoorAt"),
            transpiler:new HarmonyMethod(typeof(CabinDrawing),nameof(FilterDoorPicks)));
        harmony.Patch(AccessTools.Method(host,"Turned"),postfix:new HarmonyMethod(typeof(CabinDrawing),nameof(Leaf)));
    }

    // 0.51's door picker iterates every leaf before the mod's ground
    // click runs. Filter before nearest-hit selection, not after it. Keep
    // the snapshot intact for door animation, AI and real door orders.
    static IEnumerable<CodeInstruction> FilterDoorPicks(IEnumerable<CodeInstruction> instructions,MethodBase original)
    {
        var doors=AccessTools.PropertyGetter(typeof(WorldSnapshot),nameof(WorldSnapshot.DoorPicks));
        var hidden=AccessTools.PropertyGetter(original.DeclaringType,"CarrierSiteHidden");
        var visible=AccessTools.Method(typeof(CabinDrawing),nameof(VisibleDoors));
        foreach(var op in instructions)
        {
            if (!op.Calls(doors)) { yield return op; continue; }
            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0).MoveLabelsFrom(op);
            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Callvirt,hidden);
            yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,visible);
        }
    }

    static IEnumerable<DoorPick> VisibleDoors(WorldSnapshot snapshot,Func<string,bool>? hidden)
    {
        var doors=snapshot.DoorPicks;
        if (hidden==null || snapshot.Extra<ShipView>() is not { } ship || !ship.Houses.Any(hidden)) return doors;
        return doors.Where(d=>!hidden(d.Building) || !ship.Houses.Contains(d.Building));
    }

    // ClosedBuildingHit already honours HiddenCarrierSites. Apply the same
    // rule to just the floor argument read by ShownInteriorHit. Never remove
    // entries shared with ViewedAt, FloorAboveViewed or the room renderer.
    static IEnumerable<CodeInstruction> FilterPick(IEnumerable<CodeInstruction> instructions)
    {
        var getter=AccessTools.PropertyGetter(typeof(WorldObjectRenderer),"InteriorView");
        var pick=AccessTools.Method(typeof(CabinDrawing),nameof(PickFloors));
        foreach(var op in instructions)
        {
            if (op.Calls(getter))
            {
                op.opcode=System.Reflection.Emit.OpCodes.Call;
                op.operand=pick;
            }
            yield return op;
        }
    }

    static IReadOnlyDictionary<string,int> PickFloors(WorldObjectRenderer scene)
    {
        var shown=scene.InteriorView;
        var hidden=scene.HiddenCarrierSites;
        if (shown.Count==0 || hidden.Count==0 && abovePassage==null) return shown;
        // InteriorIndex.ShownHit consumes the table synchronously.
        var filtered=pickFloors??=new(StringComparer.Ordinal);
        filtered.Clear();
        foreach(var pair in shown)
            if (!hidden.Contains(pair.Key) && abovePassage?.Contains(pair.Key)!=true) filtered.Add(pair.Key,pair.Value);
        return filtered;
    }

    public static bool Draw(ModMeshes meshes,BuildingSnapshot site,Matrix4x4 pose,WorldSnapshot snapshot,string? key=null)
    {
        frame=snapshot;
        current=site.Id;
        try
        {
            return meshes.DrawBuilding(key ?? $"room/{site.Id}",site.Record,pose,null,Deck.Id,site.Id);
        }
        finally { frame=null; current=null; }
    }

    static void Interior(string placementId,ref BuildingState? state)
    {
        if (current!=null && placementId.EndsWith($"/room/{current}",StringComparison.Ordinal))
            state=(state ?? new BuildingState()) with {WithInterior=true};
    }

    static void ShowShip(object __instance,int ___ViewedFloorValue,Dictionary<string,int> ___InteriorFloors)
    {
        if (Host.GetValue(__instance) is { } host && Session.GetValue(host) is ClientSession session &&
            session.CurrentSnapshot.Extra<ShipView>() is { } ship)
        {
            bool cut=ship.Houses.Length>0 && Hidden.Invoke(__instance,[Deck.ModId]) is IReadOnlyCollection<CarrierId> hidden &&
                hidden.Contains(Deck.Id);
            Show(ship,___ViewedFloorValue,___InteriorFloors,cut);
        }
    }

    internal static void Show(ShipView ship,int floor,Dictionary<string,int> visible,bool cut=false)
    {
        if (cut) return;
        // Navigation is baked asynchronously. The construction registry knows
        // which houses exist from the first restored snapshot.
        foreach(string id in ship.Houses)
        {
            if (ship.Parked && ship.Vertical==0) visible.TryAdd(id,floor);
            else visible[id]=floor;
        }
    }

    static void BindHouse(string placementId,List<PlacedMesh> __result)
    {
        if (current==null || !placementId.EndsWith($"/room/{current}",StringComparison.Ordinal)) return;
        Bind(__result,placementId,current);
    }

    internal static void Bind(List<PlacedMesh> parts,string key,string id)
    {
        for(int i=0;i<parts.Count;i++)
        {
            var p=parts[i];
            if (p.PlacementId==key) p=p with {PlacementId=id};
            if (p.ParentPlacementId==key) p=p with {ParentPlacementId=id};
            parts[i]=p;
        }
    }

    static void Leaf(PlacedMesh? site,ref Matrix4x4 __result)
    {
        if (frame==null || site is not {DoorIndex:>=0} || site.PlacementId!=current ||
            !frame.Doors.TryGetValue((site.PlacementId,site.DoorIndex),out var state) || state.Open<=0) return;
        foreach(var pick in frame.DoorPicks)
        {
            if (pick.Building!=current || pick.Door!=site.DoorIndex) continue;
            var rotation=pick.Rotation ?? Quaternion.CreateFromAxisAngle(Vector3.UnitY,pick.Yaw);
            __result.Translation+=Vector3.Transform(pick.Slide,Quaternion.Conjugate(rotation))*state.Open;
            return;
        }
    }
}
