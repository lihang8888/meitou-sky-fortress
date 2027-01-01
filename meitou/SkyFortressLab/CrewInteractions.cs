// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;

namespace SkyFortressLab;

public sealed partial class Flight
{
    internal bool DefersContact(CharacterId id,CharacterId target)=>target!=id && !target.IsNone &&
        crew.TryGetValue(id,out var r) && (r.ManualWalk || r.Disembark || r.Crossing!=0) && crew.ContainsKey(target);

    static bool ContactTask(CharacterCold c)=>c.Running?.Task is CharacterTask.Treat or
        CharacterTask.PickUp or CharacterTask.Follow or CharacterTask.Talk or CharacterTask.Loot;

    // Aboard suspends the land mover. Translate only the approach of a live
    // native task. The host still owns admission, kit use, lift and bed trips.
    bool ApproachCrew(World w,Rider r,CharacterCold c)
    {
        if (!ContactTask(c)) return false;
        var task=c.Running!;
        var target=task.Task switch
        {
            CharacterTask.Treat=>c.TreatTarget,
            CharacterTask.PickUp=>c.Carrying.IsNone ? c.CarryTarget : CharacterId.None,
            _=>task.Target
        };
        if (target.IsNone || target==r.Id || !crew.TryGetValue(target,out var other) ||
            other.Crossing!=0 || !w.Characters.TryResolveNext(target,out int slot) ||
            w.Characters.Cold(slot) is not {IsPlayer:true,CarriedBy.IsNone:true} person ||
            person.Aboard!=other.Place) return false;

        var bed=person.InWhat is { } key ? w.Fixtures.Find(key)?.Building : null;
        bool follow=task.Task==CharacterTask.Follow;
        bool change=r.Interacting!=target || r.Interaction!=task.Task || r.ContactBed!=bed;
        // Compare ship-local positions, not world positions. Keep the last
        // path while chasing a moving ally, but immediately notice floor changes.
        var at=other.Local;
        float shift=Vector3.DistanceSquared(r.Goal,at);
        if (change || Math.Abs(r.Goal.Y-at.Y)>8 ||
            shift>(follow ? 144 : 16) && w.Tick>=r.RepathInteraction)
        {
            float reach=task.Task switch
            {
                CharacterTask.Treat=>14,
                CharacterTask.PickUp=>15,
                CharacterTask.Follow=>24,
                _=>10
            };
            r.Aim(at,bed ?? (!change ? r.Work : null) ?? "@crew/"+target,reach);
            r.Interacting=target;
            r.Interaction=task.Task;
            r.ContactBed=bed;
            r.RepathInteraction=w.Tick+8;
            if (change) log?.Invoke($"tick={w.Tick} crew contact={task.Task} crew={r.Id} target={target} source={task.Source} bed={bed} at={at}");
        }
        return true;
    }
}
