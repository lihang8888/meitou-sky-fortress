// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Gameplay.Construction;
using Meitou.Game.Building;
using Meitou.Game.Host;

namespace SkyFortressLab;

// One native group. Each shape has one persistent site and one mesh. The
// building record alone describes the whole crossing, even after a reload.
internal static class SpanKit
{
    internal const int First=100444,Next=First+80;
    internal const string Label="高架伸缩栈桥";
    internal static readonly HighDeck.Kind[] All=Make();
    static HighDeck.Kind[] Make()
    {
        List<HighDeck.Kind> list=[];
        for(int n=1;n<=8;n++)
        foreach(int shift in new[]{0,-15,15,-30,30})
        {
            string side=shift==0 ? "直连" : (shift<0 ? "左偏" : "右偏")+(Math.Abs(shift)==15 ? "1.5" : "3");
            list.Add(new(First+list.Count*2,$"SkyLink{list.Count:D2}",
                FormattableString.Invariant($"{Label} {n*1.5:0.#}米 {side}"),30,0,15*n,0,shift));
        }
        return list.ToArray();
    }

    internal static HighDeck.Kind Aim(HighDeck.Piece start,Vector3 cursor,HighDeck.Kind suggestion)
    {
        var v=cursor-start.Foot;
        if (Vector3.DistanceSquared(cursor,start.At)<12*12) return suggestion;
        int n=Math.Clamp((int)MathF.Round(Vector3.Dot(v,start.Dir)/15),1,8);
        int shift=Math.Clamp((int)MathF.Round(Vector3.Dot(v,start.Side)/15),-2,2);
        return All[(n-1)*5+Math.Abs(shift)*2-(shift<0 ? 1 : 0)];
    }

    internal static HighDeck.Kind Suggest(HighDeck sky,HighDeck.Piece start)
    {
        // Prefer the nearest facing edge with a full-width opening. A
        // half-grid skew is enough to join an off-centre landing to a stair.
        foreach(var k in All)
        {
            var span=start with {Kind=k};
            var end=span.Lip;
            bool Across(int side)=>sky.Pieces.Any(p=>p.Flat(end+span.Dir*5+span.Side*(side*7.5f)));
            if ((Across(-1) && Across(1) || sky.Pieces.Any(p=>p.Kind.Run>0 &&
                (p.Foot==end && p.Dir==span.Dir || p.Lip==end && p.Dir==-span.Dir))) &&
                sky.Allows(span)) return k;
        }
        return All[0];
    }
}

internal static partial class DeckPlacement
{
    sealed record SpanPin(object Mode,HighDeck.Piece Start,HighDeck.Kind Suggestion);
    static SpanPin? pin;
    static HighDeck.Kind? previewKind;
    static readonly FieldInfo GhostField=Mode.GetField("Ghost",Instance)!;
    static readonly MethodInfo QueueSpan=Mode.GetMethod("QueueGhost",Instance)!;

    static void InstallSpans(Harmony harmony)
    {
        void Before(string method,string hook)=>harmony.Patch(Mode.GetMethod(method,Instance)!,
            prefix:new HarmonyMethod(typeof(DeckPlacement),hook));
        Before("PlaceGhost",nameof(SpanPreview));
        Before("BuildClick",nameof(SpanClick));
        Before("BuildDiscard",nameof(SpanDiscard));
        foreach(string method in new[]{"SetBuildMode","SelectCategory","SelectGroup","ModChoose"})
            Before(method,nameof(ClearSpan));
        harmony.Patch(Mode.GetMethod("get_BuildMessage",Instance)!,
            postfix:new HarmonyMethod(typeof(DeckPlacement),nameof(SpanMessage)));
    }
    static void ClearSpan()=>pin=null;
    static bool SpanDiscard(object __instance,ref bool __result)
    {
        if (pin?.Mode!=__instance) return true;
        pin=null;
        __result=true;
        return false;
    }
    static void SpanMessage(object __instance,ref string? __result)
    {
        if (pin?.Mode==__instance && string.IsNullOrWhiteSpace(__result))
            __result=$"{previewKind?.Name} · 移动鼠标调整，点击放置，右键取消起点。";
    }

    static bool SpanDeck(object mode,out Deck deck)
    {
        var player=Player.GetValue(mode);
        if (player!=null && Session.GetValue(player) is ClientSession session &&
            session.CurrentSnapshot.CarrierFloors.FirstOrDefault(f=>f.Carrier==Deck.Id) is {Closed:false} main &&
            session.CurrentSnapshot.Extra<ShipView>()?.Sky is { } sky)
        {
            high=sky;
            deck=new(main.Position,main.Rotation);
            return true;
        }
        deck=default!;
        return false;
    }

    static bool SpanClick(object __instance,bool ___Active,List<QueuedGhost> ___BuildQueue,ref bool __result)
    {
        if (!___Active || GhostField.GetValue(__instance) is not ITuple ghost ||
            ghost[3] is not BuildingBuildData data || HighDeck.TypeOf(data.Id) is not {Link:true} kind ||
            ghost[2] is not PlacementFailure.None || ghost[8] is not true ||
            ghost[0] is not Vector3 pos || ghost[1] is not Quaternion rot || !SpanDeck(__instance,out var deck)) return true;
        var piece=HighDeck.Piece.Pose("",kind,deck.ToLocal(pos),Quaternion.Conjugate(deck.Rotation)*rot,false);
        var layout=Project(deck,___BuildQueue);
        __result=true;
        if (!layout.Allows(piece) || HiddenHigh(piece.At.Y)) { pin=null; return false; }
        if (pin?.Mode!=__instance)
        {
            pin=new(__instance,piece,SpanKit.Suggest(layout,piece));
            previewKind=pin.Suggestion;
            return false;
        }
        if (pin.Start.At==piece.At && pin.Start.Dir==piece.Dir)
        {
            pin=null;
            QueueSpan.Invoke(__instance,null);
        }
        return false;
    }

    static void SpanPreview(object __instance,BuildServices host,ref BuildingBuildData building,
        ref (Vector3 Origin,Vector3 Direction) ray,ref Vector3 terrainHit)
    {
        if (HighDeck.TypeOf(building.Id) is not {Link:true}) { pin=null; return; }
        var kind=SpanKit.All[0];
        if (pin?.Mode==__instance)
        {
            var start=pin.Start;
            if (!SpanDeck(__instance,out var deck) || HiddenHigh(start.At.Y) || ray.Direction.Y>=-.0001f)
            { pin=null; return; }
            var at=deck.ToWorld(start.At);
            float t=(at.Y-ray.Origin.Y)/ray.Direction.Y;
            if (t<=0) { pin=null; return; }
            kind=SpanKit.Aim(start,deck.ToLocal(ray.Origin+ray.Direction*t),pin.Suggestion);
            // Keep the mount under the placement ray while the real mouse
            // controls only the free end. Native validation and undo still run.
            ray=(at+Vector3.UnitY*300,-Vector3.UnitY);
            terrainHit=at with {Y=terrainHit.Y};
        }
        previewKind=kind;
        var id=kind.Id;
        if (building.Id==id || host.Menu==null) return;
        foreach(var entry in host.Menu.Catalog)
            if (entry.Id==id) { building=entry; break; }
    }
}
