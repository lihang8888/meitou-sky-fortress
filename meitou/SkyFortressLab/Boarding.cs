// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Player;

namespace SkyFortressLab;

public sealed partial class Flight
{
    // Until arrival, Meitou owns both the route and the character. Keep the
    // exact order so a new player command cannot board a passer-by later.
    sealed record Approach(OrderEntry? Order,Vector3? Destination,Vector3 Foot)
    {
        public Queue<Vector3> Stops {get;}=new();
    }
    readonly Dictionary<CharacterId,Approach> incoming=[];
    readonly List<CharacterId> finished=[];
    long warningTick=-1;
    void BoardingNotice(World w,string text)
    {
        if (warningTick==w.Tick) return;
        warningTick=w.Tick;
        Report(w,text);
    }

    static bool CanBoard(World w,CharacterCold c)=>c is {IsPlayer:true,Aboard:null,ModHold:null,Animal:null} &&
        c.InSomething==default && c.CarriedBy.IsNone && c.Medical?.Incapacitated!=true &&
        (c.Carrying.IsNone || w.Characters.TryResolveNext(c.Carrying,out int body) && w.Characters.Cold(body) is {IsPlayer:true});

    internal static bool AtFoot(Vector3 p,Vector3 foot)
    {
        var d=p-foot;
        // The native group walk can finish just outside a ten-unit
        // circle. Accept the supported landing pad, not a different floor.
        return d.X*d.X+d.Z*d.Z<=16*16 && Math.Abs(d.Y)<=6;
    }

    void Board(World w,CharacterId who,Vector3? destination=null,bool append=false)
    {
        if (!active || !helm.Landed || !helm.Ramp || landing is not { } foot)
        { BoardingNotice(w,"请先停泊并放下船首舷梯。"); return; }
        if (!w.Characters.TryResolveNext(who,out int i) || w.Characters.Cold(i) is not { } c || !CanBoard(w,c))
        { BoardingNotice(w,"请选择可自由行动的队员。"); return; }
        if (incoming.TryGetValue(who,out var current) && current.Foot==foot &&
            ReferenceEquals(current.Order,c.OrderQueue.Front))
        {
            if (append && current.Destination!=null && destination is { } next)
                AppendStop(w,current.Stops,next);
            else incoming[who]=new(current.Order,destination,foot);
            return;
        }
        incoming.Remove(who);
        if (AtFoot(w.Characters.Next[i].Position,foot))
        {
            PlayerOrders.Stop(w,i,c);
            incoming.Add(who,new(null,destination,foot));
        }
        else
        {
            var check=w.GiveOrder(who,TaskType.MoveCusOrdered,point:foot);
            if (!check.CanRun || c.OrderQueue.Front is not {IsMove:true} order)
            { BoardingNotice(w,"无法前往梯脚，请检查地面通道。"); return; }
            incoming.Add(who,new(order,destination,foot));
        }
        log?.Invoke($"tick={w.Tick} boarding approach {who} from={w.Characters.Next[i].Position} foot={foot} deck={destination}");
    }

    void AdvanceBoarding(World w)
    {
        if (incoming.Count==0) return;
        finished.Clear();
        foreach(var (id,request) in incoming)
        {
            finished.Add(id);
            if (!w.Characters.TryResolveNext(id,out int slot) || w.Characters.Cold(slot) is not { } c || !CanBoard(w,c)) continue;
            var order=c.OrderQueue.Front;
            if (order!=null && !ReferenceEquals(order,request.Order)) continue;
            if (!helm.Landed || !helm.Ramp || landing!=request.Foot)
            {
                if (order!=null) PlayerOrders.Stop(w,slot,c);
                continue;
            }
            var at=w.Characters.Next[slot].Position;
            if (!AtFoot(at,request.Foot))
            {
                if (order!=null) finished.RemoveAt(finished.Count-1);
                else log?.Invoke($"tick={w.Tick} boarding interrupted {id} ground={at} foot={request.Foot}");
                continue;
            }
            if (helm.Extension<1) { finished.RemoveAt(finished.Count-1); continue; }
            if (!SafeFoot(w,out _)) { BoardingNotice(w,"梯脚已无法站立，登船取消。"); continue; }
            var saved=w.LastingIds.GetOrGive(id);
            if (saved.IsNone) continue;
            PlayerOrders.Stop(w,slot,c);
            if (owner.IsNone) owner=saved;
            var r=new Rider(id,saved,at,helm.Pose.ToLocal(at)){Crossing=1};
            r.Aim(request.Destination ??
                new Vector3((crew.Count%11)*15,16,-(crew.Count/11%24)*15));
            foreach(var point in request.Stops) r.Stops.Enqueue(point);
            crew.Add(id,r);
            c.Aboard=r.Place;
            log?.Invoke($"tick={w.Tick} aboard {id}, crew={crew.Count} at={at} destination={r.Goal}");
        }
        foreach(var id in finished) incoming.Remove(id);
    }
}
