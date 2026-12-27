// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Construction;
using Meitou.Game.Building;
using Meitou.Game.Host;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace SkyFortressLab;

internal static partial class DeckPlacement
{
    // Meitou 0.51 uses a separate surface probe for axis drags, then
    // reconstructs the entire placement query on every move and nudge.
    static class EditFields
    {
        internal static readonly FieldInfo QueueField=Mode.GetField("BuildQueue",Instance)!;
        internal static readonly FieldInfo GizmoField=Mode.GetField("Gizmo",Instance)!;
        internal static readonly PropertyInfo Selected=GizmoField.FieldType.GetProperty("SelectedQueuedIndex",Instance)!;
        internal static readonly FieldInfo Original=GizmoField.FieldType.GetField("_dragOriginGhost",Instance)!;
        internal static readonly PropertyInfo PlaceDrag=Mode.GetProperty("PlaceDragging",Instance)!;
        internal static readonly PropertyInfo AxisDrag=GizmoField.FieldType.GetProperty("Dragging",Instance)!;
    }

    internal static bool Dragging(object mode)=>EditFields.PlaceDrag.GetValue(mode) is true ||
        EditFields.GizmoField.GetValue(mode) is { } gizmo && EditFields.AxisDrag.GetValue(gizmo) is true;

    static void InstallAdjustments(Harmony harmony)
    {
        var gizmo=EditFields.GizmoField.FieldType;
        var height=new HarmonyMethod(typeof(DeckPlacement),nameof(AdjustmentHeight));
        harmony.Patch(gizmo.GetMethod("SurfaceY",Instance)!,prefix:height);
        harmony.Patch(gizmo.GetMethod("FurnitureSurfaceY",Instance)!,prefix:height);
        harmony.Patch(Mode.GetMethod("GizmoQuery",Instance)!,
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(AdjustmentQuery)));
        harmony.Patch(Mode.GetMethod("JudgeGizmoPosition",Instance)!,
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(GuardAdjustment)));
        log?.Invoke("Deck placement: queued adjustment hooks installed");
    }

    readonly record struct Anchor(WorldSnapshot Snapshot,QueuedGhost Ghost,CarrierFloor? DeckFloor)
    {
        public (Vector3 Hit,GhostFloor Floor)? At(Vector3 p)
        {
            // Probe from the original storey, even if a previous preview
            // missed the floor or the player changed the displayed storey.
            var eye=new Vector3(p.X,Ghost.Position.Y+24,p.Z);
            return Rooms?.Pick(Snapshot,eye,-Vector3.UnitY,256,Ghost.Parent,Ghost.Floor);
        }
    }

    static Anchor? AnchorOf(object build,int index)
    {
        if (index<0 || EditFields.QueueField.GetValue(build) is not List<QueuedGhost> queue || index>=queue.Count ||
            Player.GetValue(build) is not { } player || Session.GetValue(player) is not ClientSession session)
            return null;
        var snapshot=session.CurrentSnapshot;
        if (snapshot.Extra<ShipView>() is not { } ship) return null;
        var gizmo=EditFields.GizmoField.GetValue(build)!;
        var ghost=queue[index];
        // BeginAxisDrag resolves the offset before replacing the previous
        // drag's origin. Do not borrow a different blueprint's parent.
        if (EditFields.Original.GetValue(gizmo) is QueuedGhost original &&
            (int)EditFields.Selected.GetValue(gizmo)! == index && original.Building.Id==ghost.Building.Id &&
            original.Parent==ghost.Parent && original.Floor==ghost.Floor)
            ghost=original;
        if (ghost.Parent is { } parent)
            return ship.Houses.Contains(parent) ? new(snapshot,ghost,null) : null;
        var floor=snapshot.CarrierFloors.FirstOrDefault(f=>f.Carrier==Deck.Id && !f.Closed && f.Holds(ghost.Position,8));
        return floor==null ? null : new(snapshot,ghost,floor);
    }

    static bool AdjustmentHeight(object __instance,object build,Vector3 candidate,ref float __result)
    {
        if (AnchorOf(build,(int)EditFields.Selected.GetValue(__instance)!) is not { } anchor) return true;
        if (anchor.DeckFloor is { } deck) __result=deck.Position.Y+deck.Height;
        else
        {
            var hit=anchor.At(candidate) ?? anchor.At(anchor.Ghost.Position);
            __result=(anchor.Ghost.Building.CeilingPlacement ? hit?.Floor.Ceiling : hit?.Hit.Y)
                ?? anchor.Ghost.Position.Y;
        }
        return false;
    }

    static void AdjustmentQuery(object __instance,int ignoreQueueIndex,ref PlacementQuery __result)
    {
        if (AnchorOf(__instance,ignoreQueueIndex) is not { } anchor) return;
        if (anchor.DeckFloor is { } deck)
        {
            __result=__result with {On=null,Floor=anchor.Ghost.Floor,Carrier=Deck.Id,Surface=deck.Position.Y+deck.Height};
            return;
        }
        var hit=anchor.At(__result.Position);
        __result=__result with {On=hit?.Floor,Floor=anchor.Ghost.Floor,Carrier=Deck.Id};
    }

    static void GuardAdjustment(object __instance,int ignoreQueueIndex,Vector3 position,
        ref (PlacementFailure Failure,string? Refusal,GhostFloor? Floor,Vector2[]? Hull) __result)
    {
        if (AnchorOf(__instance,ignoreQueueIndex) is not { } anchor) return;
        if (anchor.DeckFloor is { } floor ? floor.Holds(position,8) :
            __result.Floor is { } room && room.Building==anchor.Ghost.Parent && room.Floor==anchor.Ghost.Floor)
            return;
        // JudgeDrag updates the queue before release, even for invalid moves.
        // A null floor keeps the prior parent until native cancel/undo runs.
        __result=(PlacementFailure.RefusedByMod,"请在原楼层内调整蓝图。",null,__result.Hull);
    }
}
