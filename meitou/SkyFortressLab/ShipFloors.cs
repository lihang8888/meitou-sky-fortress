// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Simulation;
using FloorUi = (System.Func<int> Get,System.Action<int> Step,System.Func<(int Min,int Max)> Bounds);

namespace SkyFortressLab;

// The negative number belongs only to the display. Native rooms, ghost
// placement and the game's follow logic continue to see the real floors.
internal sealed class ShipFloors(Bridge bridge,FloorUi original)
{
    static readonly ConditionalWeakTable<object,ShipFloors> views=new();
    static readonly System.Reflection.PropertyInfo Floor=AccessTools.Property(DeckPlacement.Player.FieldType,"Floor");
    internal static void Install(Harmony harmony,Type interiorView)=>
        harmony.Patch(AccessTools.Method(interiorView,"StepFloor"),
            prefix:new HarmonyMethod(typeof(ShipFloors),nameof(Step)));

    internal static bool Bind(object player,Bridge control)
    {
        if (Floor.GetValue(player) is not FloorUi ui || ui.Step.Target is not { } view) return false;
        // GameBoot supplies the same InteriorView.StepFloor for both UI
        // layouts. Preserve the step delegate and never stack our getters.
        if (ui.Get.Target is ShipFloors prior) ui=prior.Original;
        var link=new ShipFloors(control,ui);
        views.AddOrUpdate(view,link);
        FloorUi display=(link.Number,ui.Step,link.Limits);
        Floor.SetValue(player,display);
        return true;
    }

    FloorUi Original=>original;
    int Number()=>bridge.ShipInView && bridge.Cutaway ? -1 : original.Get();
    (int,int) Limits()
    {
        var bounds=original.Bounds();
        if (!bridge.ShipInView) return bounds;
        if (bridge.Cutaway) return (-1,bounds.Max);
        return bounds.Min==0 && !bridge.FloorDrag ? (-1,bounds.Max) : bounds;
    }

    static bool Step(object __instance,int step,ref int ___ViewedFloorValue,int ____minFloor)
    {
        if (!views.TryGetValue(__instance,out var link) ||
            !link.Control.StepShipFloor(step,___ViewedFloorValue,____minFloor)) return true;
        ___ViewedFloorValue=0;
        return false;
    }
    Bridge Control=>bridge;
}

public sealed partial class Bridge
{
    internal bool ShipInView {get;private set;}
    internal bool FloorDrag {get;private set;}
    bool resumeHold;

    internal void LocateShip(Deck? pose,Vector3 eye,Vector3 target,CharacterId? follow,bool dragging)
    {
        FloorDrag=dragging;
        bool wasHere=ShipInView;
        ShipInView=InView(pose,eye,target,follow);
        if (wasHere && !ShipInView && Cutaway)
        {
            resumeHold=true;
            Section(false);
        }
        else if (!wasHere && ShipInView && resumeHold)
        {
            resumeHold=false;
            Section(true);
        }
    }

    bool InView(Deck? pose,Vector3 eye,Vector3 target,CharacterId? follow)
    {
        if (pose is not { } deck || ship==null) return false;
        // An attached lens follows the rendered hull even when the host's
        // ground pivot is far behind it. Free view uses the actual focus.
        if (camera.Mode!=DeckCamera.Lens.Free)
            return true;
        if (follow is {IsNone:false} id && !ship.Riders.Contains(id)) return false;
        var p=deck.ToLocal(target);
        if (p.Y is >=-105 and <=400 &&
            (Deck.Inside(p.X,p.Z,ship.Stairs,ship.Terraces) || Hold.Interior(p) ||
             Math.Abs(p.X)<=530 && p.Z is >=-738 and <=600))
            return true;
        // The strategy camera can still have its target on terrain. Count
        // a deck under the crosshair only if it lies in front of that point.
        return Flight.PickWalk(deck,eye,target-eye,out _,out float t,ship.Stairs,ship.Terraces) && t<=1;
    }

    internal bool StepShipFloor(int step,int floor,int minimum)
    {
        if (!ShipInView || step==0) return false;
        if (!Cutaway && (step>0 || floor!=0 || minimum<0)) return false;
        if (!FloorDrag)
        {
            Section(step<0);
            // Step itself commits zero. Do not erase a subsequent Up
            // delivered in the same input batch.
            resetFloor=false;
        }
        return true;
    }
}
