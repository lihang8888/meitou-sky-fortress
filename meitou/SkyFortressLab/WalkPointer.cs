// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Gameplay.Construction;
using Meitou.Game.Building;
using Meitou.Game.Rendering.Overlays;
using Meitou.Modding;

namespace SkyFortressLab;

// GroundPress returns before MoveMarker.PlaceMarker. Use the same
// client-side services as a vanilla walk, without issuing a second MoveOrder.
internal sealed class WalkPointer(Action<string> log)
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly PropertyInfo? Ui=typeof(ModFrame).GetProperty("Ui",Instance);
    object? player;
    internal Bridge? Controls {get;set;}
    int? floorWorld;
    internal bool Dragging=>player!=null && Build?.GetValue(player) is { } mode && DeckPlacement.Dragging(mode);
    Func<string?>? building;
    internal string? SelectedSite=>building?.Invoke();
    static readonly PropertyInfo? Build=DeckPlacement.Player.FieldType.GetProperty("Build",Instance);
    static readonly FieldInfo? Ghost=Build?.PropertyType.GetField("Ghost",Instance);
    internal (string Record,Vector3 At)? PipeGhost(Meitou.Simulation.WorldSnapshot snapshot)
    {
        if (player==null || Build?.GetValue(player) is not { } mode ||
            Ghost?.GetValue(mode) is not ITuple {Length:>=6} ghost || ghost[0] is not Vector3 at ||
            ghost[3] is not BuildingBuildData {Id:ShipTown.Tap or ShipTown.OilInlet} data) return null;
        bool aboard=ghost[5] is GhostFloor room
            ? snapshot.Buildings.Any(b=>b.Id==room.Building && b.Carrier==Deck.Id)
            : snapshot.CarrierFloors.Any(f=>f.Carrier==Deck.Id && f.Holds(at,8));
        return aboard ? (data.Id,at) : null;
    }
    Func<Meitou.Simulation.CharacterId?>? followed;
    internal Meitou.Simulation.CharacterId? Followed=>followed?.Invoke();
    internal Meitou.Game.Host.ClientSession? Session()=>player==null ? null :
        DeckPlacement.Session.GetValue(player) as Meitou.Game.Host.ClientSession;
    Func<(Vector3,Vector3),float,bool>? obscuredOwn;
    Action<Vector3,bool>? place;
    Func<MarkerRenderer?>? markers;
    MarkerRenderer? tracking;
    Vector3 at,local;

    internal void Update(ModFrame frame,Deck? deck)
    {
        Bind(Ui?.GetValue(frame));
        if (Controls!=null && player!=null && floorWorld!=frame.WorldNumber && ShipFloors.Bind(player,Controls))
            floorWorld=frame.WorldNumber;
        Follow(deck);
    }

    void Bind(object? ui)
    {
        if (ReferenceEquals(player,ui)) return;
        player=ui;
        floorWorld=null;
        tracking=null;
        followed=null;
        building=null;
        obscuredOwn=null;
        place=null;
        markers=null;
        if (ui==null) return;
        var type=ui.GetType();
        if (type.GetProperty("BuildingSelection",Instance)?.GetValue(ui) is { } selection &&
            selection.GetType().GetField("Selected",Instance) is { } field &&
            field.FieldType.GetProperty("SiteId",Instance) is { } site)
            building=()=>field.GetValue(selection) is { } value ? site.GetValue(value) as string : null;
        followed=type.GetProperty("Follow",Instance)?.GetMethod?.CreateDelegate<Func<Meitou.Simulation.CharacterId?>>(ui);
        obscuredOwn=type.GetMethod("ObscuredOwn",Instance)?.CreateDelegate<Func<(Vector3,Vector3),float,bool>>(ui);
        markers=type.GetProperty("Markers",Instance)?.GetMethod?.CreateDelegate<Func<MarkerRenderer?>>(ui);
        if (type.GetProperty("MoveMarker",Instance)?.GetValue(ui) is { } marker)
            place=marker.GetType().GetMethod("PlaceMarker",Instance)?.CreateDelegate<Action<Vector3,bool>>(marker);
        log($"walk pointer own={obscuredOwn!=null} marker={place!=null}");
    }

    internal bool Blocked(UiPickContext pick,float t,Deck deck,ShipView ship,Vector3 target,bool cabin)
    {
        if (!pick.Obscured(t)) return false;
        // An empty house is drawn closed. Its own mask hides even a real
        // floor hit. Use Meitou's own-inside test only for that room; it
        // still tests terrain, unrelated houses, and visible walls.
        var ray=(pick.Origin,pick.Direction);
        var hit=deck.ToLocal(pick.Origin+t*pick.Direction)+CabinNavigation.Offset;
        bool inside=cabin && ship.Rooms.Any(r=>r.Volume.Contains(hit) && r.Supports(target+CabinNavigation.Offset));
        bool blocked=!inside || obscuredOwn==null || obscuredOwn(ray,t);
        log($"tick={pick.Tick} walk occlusion target={target} cabin={cabin} inside={inside} blocked={blocked}");
        return blocked;
    }

    internal void Mark(Deck deck,Vector3 point)
    {
        local=point;
        at=deck.ToWorld(local);
        place?.Invoke(at,false);
        tracking=markers?.Invoke();
    }

    // Strength and lifetime belong to Meitou. Stop following immediately
    // when another order replaces this marker, even on a paused frame.
    internal void Follow(Deck? deck)
    {
        if (tracking==null) return;
        if (deck is not { } pose || tracking.Strength<=0 || tracking.At!=at ||
            tracking.Attack || markers?.Invoke()!=tracking) { tracking=null; return; }
        tracking.At=at=pose.ToWorld(local);
    }
}
