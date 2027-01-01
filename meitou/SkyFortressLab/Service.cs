// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed record ServiceOrder(CharacterId Who,bool Water,bool Depot=false):SimCommand;
internal sealed record Errand(string Machine,string? Store,bool Water,Vector3 Return);

public sealed partial class Flight
{
    long nextExitWarning;
    string? lastCampWarning;
    internal bool MayRemove(World w,BuildSite site)
    {
        var at=site.Carried!.Local;
        if (HighDeck.TypeOf(site.Record) is { } kind)
        {
            bool Block(string reason,string detail)
            {
                if (site.Id!=lastCampWarning || w.Tick>=nextExitWarning)
                {
                    lastCampWarning=site.Id;
                    Report(w,$"{kind.Name}暂不能拆除，{reason}");
                    log?.Invoke($"tick={w.Tick} high deck removal blocked site={site.Id} at={at} {detail}");
                    nextExitWarning=w.Tick+90;
                }
                return false;
            }
            var piece=town.Sky.Pieces.FirstOrDefault(p=>p.Id==site.Id);
            if (piece==null) return Block("请等待高架布局更新。","missing layout");
            // A socket is only the construction origin of a neighbouring
            // structure. It does not imply ownership or a removal order.
            if (!site.Complete) return true;
            bool On(Vector3 p)=>piece.Holds(p) &&
                !(piece.Kind.Root && Math.Abs(p.Y-16)<.1f && Deck.Inside(p.X,p.Z)) &&
                !Array.Exists(town.Sky.Built,other=>other!=piece && other.Holds(p));
            foreach(var r in crew.Values)
            {
                bool here=On(r.Local);
                if (!here && !On(r.Goal) && !r.Stops.Any(On) &&
                    !(r.Errand is { } job && On(job.Return))) continue;
                var name=w.Characters.Cold(r.Id.Slot)?.Name;
                if (string.IsNullOrWhiteSpace(name)) name=$"队员 #{r.Id.Slot}";
                return Block(here ? $"请先移走「{name}」。" : $"「{name}」的路线经过这里，请先改道。",
                    $"crew={r.Id} local={r.Local} goal={r.Goal}");
            }
            foreach(var c in loose.Values)
                if (!Recoverable(c) && On(c.Local)) return Block("请先捡起平台上的掉落物。",$"item={c.Item.Record} at={c.Local}");
            foreach(var (id,i) in incoming)
                if (i.Destination is { } dest && On(dest) || i.Stops.Any(On))
                    return Block("有队员正前往这里，请先取消移动命令。",$"incoming={id}");
            foreach(var b in w.Buildings.All)
            {
                if (b==site || b.Destroyed || HighDeck.TypeOf(b.Record)!=null ||
                    b.Carried is not { } mount || mount.Carrier!=Deck.Id ||
                    !(On(mount.Local) || town.CrossesPiece(b.Id,piece))) continue;
                var name=w.SystemOf<ConstructionSystem>()?.Data(b.Record)?.Name ?? b.Record;
                return Block($"请先{(b.Complete ? "移走" : "取消")}占用此处的「{name}」。",
                    $"building={b.Id} record={b.Record} local={mount.Local}");
            }
            return true;
        }
        bool last=site.Record!=Hold.Ladder && !w.Buildings.All.Any(b=>b!=site && town.Has(b.Id) &&
            (b.Record is Deck.Stair or Hold.Door) && b.Complete && !b.Destroyed && !b.Hibernated && !b.Dismantling);
        bool Needs(Vector3 p)=>last && p.Z<=Deck.SternEdge || site.Record switch
        {
            Deck.Stair=>Math.Abs(p.X-at.X)<21 && p.Z is >-738 and <-596,
            Hold.Door=>Math.Abs(p.X-at.X)<23 && p.Y<-40 && p.Z is >Deck.SternEdge and <-590,
            _=>Math.Sign(p.X)==Math.Sign(at.X) && Math.Abs(p.X)>296 && Hold.Below(p) && p.Z is >=-82 and <=82
        };
        foreach(var r in crew.Values)
        {
            if (!Needs(r.Local) && !Needs(r.Goal) && !r.Steps.Any(Needs) && !r.Stops.Any(Needs) &&
                !(r.Errand is { } job && Needs(job.Return))) continue;
            if (w.Tick>=nextExitWarning)
            {
                Report(w,"通道有人通行或尾台仍有人，请撤回队员再拆除。");
                nextExitWarning=w.Tick+90;
            }
            return false;
        }
        return true;
    }

    const string Depot="@fuel";
    static readonly Vector3 OilDesk=Hold.Console(new(-160,-48,-245));
    const string Fuel="1514-gamedata.base";

    void BeginService(World w,ServiceOrder order)
    {
        if (!crew.TryGetValue(order.Who,out var r) || r.Crossing!=0 ||
            w.Characters.Cold(r.Id.Slot) is not {Inventory:{ } bag} c || c.Aboard!=r.Place ||
            c.Medical?.Incapacitated==true || c.ModHold!=null) return;
        var type=order.Water ? ShipTown.Pump : ShipTown.Engine;
        if (order.Depot && (order.Water || town.Room==0)) { Report(w,"油库已满。"); return; }
        int Reserved(string site)=>crew.Values.Count(worker=>worker!=r && worker.Errand?.Machine==site);
        var target=order.Depot ? null : w.Buildings.All.Where(s=>(s.Record==type && s.Carried?.Carrier==Hold.Id ||
            order.Water && s.Record==ShipTown.Tap && s.Carried?.Carrier==Deck.Id) && s.Complete &&
            !s.Destroyed && !s.Hibernated && !s.Dismantling && town.Has(s.Id) && w.Machines.Find(s.Id) is { } m &&
            (order.Water ? m.Output?.Count>0 : m.Inputs.Length>0 &&
                m.Inputs[0].Count+Reserved(s.Id)<ShipTown.FuelLimit(m.Inputs[0])))
            .OrderBy(s=>order.Water ? (s.Record==ShipTown.Tap ? 0 : 1) : w.Machines.Find(s.Id)!.Inputs[0].Count+Reserved(s.Id))
            .ThenBy(s=>Vector3.DistanceSquared(s.Carried!.Local,r.Local)).FirstOrDefault();
        if (!order.Depot && target==null) { Report(w,order.Water ? "终端和机舱暂无可取的水。" : "没有需要燃料的机舱轮机。"); return; }
        BuildSite? store=null;
        if (!order.Water && !bag.All().Any(i=>i.Record==Fuel))
        {
            store=w.Buildings.All.Where(s=>s.Carried?.Carrier==Deck.Id && s.Complete && !s.Destroyed &&
                !s.Dismantling && !s.Hibernated && s.Owner==w.Player.Faction && town.Has(s.Id) &&
                w.Machines.Find(s.Id) is {Closed:false,Storage:{ } grid} && grid.Items.Any(i=>i.Record==Fuel))
                .OrderBy(s=>Vector3.DistanceSquared(s.Carried!.Local,r.Local)).FirstOrDefault();
            if (store==null) { Report(w,"背包和船上仓库都没有燃料。"); return; }
        }
        PlayerOrders.Stop(w,r.Id.Slot,c);
        r.Disembark=false;
        r.ShoreGoal=null;
        var trip=new Errand(target?.Id ?? Depot,store?.Id,order.Water,r.Local);
        r.Aim(store?.Carried?.Local ?? (target==null ? OilDesk : Panel(target)),reach:store!=null ? 45 : target?.Record==ShipTown.Tap ? 22 : 5,manual:true);
        r.Errand=trip;
        log?.Invoke($"tick={w.Tick} service crew={r.Id} store={trip.Store} machine={trip.Machine} water={trip.Water}");
    }

    // The deck grid can approach a small faucet from any free side.
    // On a room mesh use the open space in front of the spout.
    static Vector3 Panel(BuildSite s)=>s.Record==ShipTown.Tap
        ? s.Container==null ? s.Carried!.Local : s.Carried!.Local-Vector3.Transform(Vector3.UnitZ*13,s.Carried.Turn)
        : Hold.Console(s.Carried!.Local);

    // Run on the next input phase, with people and machines on the same
    // tick's transform. Native inventory commands check capacity, ownership,
    // range and item identity, and perform the actual transfer.
    void Serve(World w,Rider r)
    {
        if (r.Errand is not { } leg || r.Version<0 || r.Steps.Count>0) return;
        if (r.Blocked && Cabins?.Busy==true) return;
        r.Errand=null;
        if (r.Blocked || w.Characters.Cold(r.Id.Slot) is not {Inventory:{ } bag} person || person.Aboard!=r.Place ||
            person.Medical?.Incapacitated==true || w.SystemOf<ProductionSystem>() is not { } prod) return;
        var site=leg.Machine==Depot ? null : w.Buildings.Find(leg.Machine);
        if (leg.Machine!=Depot && (!town.Has(leg.Machine) ||
            site is not { Complete:true,Destroyed:false,Carried:{ } mount } ||
            mount.Carrier!=(site.Record==ShipTown.Tap ? Deck.Id : Hold.Id))) return;
        if (!leg.Water && leg.Machine!=Depot && (w.Machines.Find(leg.Machine) is not {Inputs.Length:>0} motor ||
            motor.Inputs[0].Count>=ShipTown.FuelLimit(motor.Inputs[0])))
        {
            Report(w,"轮机已满或不可用，取消本次补油。");
            r.Aim(leg.Return,manual:true);
            return;
        }
        if (leg.Store is { } store)
        {
            if (!town.Has(store) || w.Machines.Find(store) is not {Closed:false,Storage:{ } source}) return;
            var index=source.Items.FindIndex(i=>i.Record==Fuel);
            if (leg.Machine==Depot && town.Room==0) { Report(w,"油库已满。"); r.Aim(leg.Return,manual:true); return; }
            if (index>=0)
                prod.Inputs(w,[new TakeFromMachine(r.Id,store,-1,index,leg.Machine==Depot ? Math.Min(town.Room,source.Items[index].Quantity) : 1){Tick=w.Tick}]);
            if (!bag.All().Any(i=>i.Record==Fuel)) { Report(w,"取料失败，请检查背包与仓库。"); return; }
            r.Aim(site==null ? OilDesk : Panel(site),reach:5,manual:true);
            r.Errand=leg with {Store=null};
            return;
        }
        if (leg.Machine==Depot)
        {
            if (Vector3.DistanceSquared(r.Local,OilDesk)>14*14) return;
            int total=0;
            foreach(var item in bag.All().Where(i=>i.Record==Fuel && !i.LockedOn && InventoryCommands.IsMovableSection(i.Section)).ToArray())
            {
                var owner=bag.Items.Contains(item) ? bag : bag.Backpack?.Contents;
                if (owner==null || !owner.Items.Contains(item)) continue;
                int n=town.Deposit(item.Quantity);
                if (n==0) break;
                item.Quantity-=n;
                if (item.Quantity==0) owner.Remove(item);
                total+=n;
            }
            Report(w,total>0 ? $"入库 {total} 份燃料，开阀轮机会自动补油。" : "未入库，请检查油库余量与背包。");
            log?.Invoke($"tick={w.Tick} depot crew={r.Id} fuel={total}");
            r.Aim(leg.Return,manual:true);
            return;
        }
        if (site==null || w.Machines.Find(leg.Machine) is not { } machine) return;
        float reach=site.Record==ShipTown.Tap ? 23 : 16;
        if (Vector3.DistanceSquared(r.Local,Panel(site))>reach*reach) return;
        if (leg.Water)
        {
            int before=machine.Output?.Count ?? 0;
            prod.Inputs(w,[new TakeFromMachine(r.Id,site.Id,-2,Count:1){Tick=w.Tick}]);
            if (machine.Output?.Count>=before) { Report(w,"取水失败，请检查储水和背包空间。"); return; }
        }
        else
        {
            var all=bag.All().ToList();
            int index=all.FindIndex(i=>i.Record==Fuel);
            if (index<0) { Report(w,"船员没有携带燃料。"); return; }
            var token=InventoryItemToken.Of(InventoryItemView.Of(index,all[index]));
            int before=machine.Inputs[0].Count;
            prod.Inputs(w,[new PutInMachine(r.Id,token,site.Id,0,Count:1){Tick=w.Tick}]);
            if (machine.Inputs[0].Count<=before) { Report(w,"补给未完成，燃料留在背包中。"); return; }
        }
        log?.Invoke($"tick={w.Tick} delivered crew={r.Id} machine={leg.Machine} water={leg.Water}");
        r.Aim(leg.Return,manual:true);
    }
}
