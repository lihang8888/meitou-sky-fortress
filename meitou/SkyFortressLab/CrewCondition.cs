// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace SkyFortressLab;

public sealed partial class Flight : ICombatHitObserver
{
    // Observe only resolved hits. Keep the host's damage, armour, allegiance
    // and hit rules intact. A projectile's firer may have moved or despawned.
    void ICombatHitObserver.HitResolved(World w,in CombatHit hit)
    {
        if (log==null || !crew.TryGetValue(hit.Victim,out var rider)) return;
        var victim=w.Characters.Cold(hit.Victim.Slot);
        CharacterCold? source=null;
        Vector3? at=null;
        if (!hit.Attacker.IsNone && w.Characters.TryResolveNext(hit.Attacker,out int slot))
        {
            source=w.Characters.Cold(slot);
            at=w.Characters.Next[slot].Position;
        }
        var gun=source?.Gunning;
        var weapon=hit.Source switch
        {
            CombatHitSource.Projectile when gun!=null=>w.Buildings.Find(gun)?.Record,
            CombatHitSource.Projectile=>source?.Fighter?.Crossbow?.Data.StringId,
            CombatHitSource.Melee=>source?.Fighter?.Weapon?.Data.StringId,
            _=>null
        };
        var dmg=hit.Damage;
        rider.LastHit=hit.Tick;
        log($"tick={hit.Tick} ship hit victim={hit.Victim} name={victim?.Name} local={rider.Local} world={hit.VictimPosition} crossing={rider.Crossing} " +
            $"source={hit.Source} attacker={hit.Attacker} by={source?.Name} aboard={crew.ContainsKey(hit.Attacker)} faction={source?.Faction}/{victim?.Faction} " +
            $"attackerNow={at} dyNow={hit.VictimPosition.Y-at?.Y:F1} weaponNow={weapon ?? "unknown"} gunNow={gun} intended={hit.Intended} travel={hit.Travel} " +
            $"part={hit.Part} cut={dmg.Cut:F2} blunt={dmg.Blunt:F2} pierce={dmg.Pierce:F2} stun={dmg.ExtraStun:F2} blood={victim?.Medical?.Blood:F2} bleeding={victim?.Medical?.Bleeding:F3}");
    }

    void ObserveCondition(World w,Rider rider,CharacterCold c)
    {
        if (log==null || c.Medical is not { } m) return;
        bool down=m.Dead || m.Incapacitated;
        if (rider.Down!=down)
        {
            rider.Down=down;
            log($"tick={w.Tick} ship condition crew={rider.Id} name={c.Name} down={down} dead={m.Dead} local={rider.Local} lastHitTick={rider.LastHit} blood={m.Blood:F2} bleeding={m.Bleeding:F3} hunger={m.Hunger:F3} fed={m.Fed:F3}");
        }
        if (!down && m.Hunger<1.5f && m.Fed<=0 && w.Tick>=rider.NextFoodLog)
        {
            rider.NextFoodLog=w.Tick+900;
            log($"tick={w.Tick} ship hungry crew={rider.Id} name={c.Name} hunger={m.Hunger:F3} task={c.Running?.Task} source={c.Running?.Source} row={c.Running?.Row} combat={c.InCombat} manual={rider.ManualWalk} store={rider.MealSite} blocked={rider.Blocked} local={rider.Local}");
        }
    }
}
