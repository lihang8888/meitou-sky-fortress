// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation;

namespace SkyFortressLab;

public sealed partial class Flight
{
    sealed record Passenger(LastingId Id,Vector3 Home,Vector3 Local,bool Sitting);
    readonly List<Passenger> pending=[];
    bool reland,oldBow,oldFlat,oldSide;
    string? savedSeat;
    readonly Dictionary<LastingId,Vector3> transit=new();

    public void Hash(ref StateHasher h)
    {
        h.Add(active);
        if (!active) return;
        h.Add(owner.Value);
        helm.Hash(ref h);
        h.Add(town.Terraces);
        town.HashEnergy(ref h);
        HashLoose(ref h);
        h.Add(incoming.Count);
        foreach (var (id,p) in incoming)
        {
            h.Add(p.Stops.Count);
            foreach(var stop in p.Stops) h.Add(stop);
            h.Add(id.Slot); h.Add(p.Foot); h.Add(p.Destination.HasValue);
            if (p.Destination is { } target) h.Add(target);
        }
        h.Add(crew.Count);
        foreach (var r in crew.Values)
        {
            h.Add(r.Stops.Count);
            foreach(var stop in r.Stops) h.Add(stop);
            h.Add(r.Saved.Value); h.Add(r.Home); h.Add(r.Local); h.Add(r.Goal);
            h.Add(r.Errand!=null);
            if (r.Errand is { } leg)
            {
                foreach(char ch in leg.Machine) h.Add((int)ch);
                h.Add(0);
                foreach(char ch in leg.Store ?? "") h.Add((int)ch);
                h.Add(leg.Water);
                h.Add(leg.Return);
            }
            h.Add(r.Disembark); h.Add(r.Crossing); h.Add(r.ManualWalk);
            h.Add(r.ShoreGoal.HasValue);
            if (r.ShoreGoal is { } point) h.Add(point);
        }
    }

    public void Write(Stream stream)
    {
        using var b=new BinaryWriter(stream,System.Text.Encoding.UTF8,true);
        b.Write(13);
        b.Write(active);
        if (!active) return;
        b.Write(owner.Value); // None is valid until the first boarding.
        b.Write(helm.Position.X); b.Write(helm.Position.Y); b.Write(helm.Position.Z);
        b.Write(helm.Yaw); b.Write(helm.Altitude); b.Write(helm.Landed);
        b.Write(""); // pre-0.7 automatic seat id
        b.Write(crew.Count);
        foreach (var r in crew.Values)
        {
            b.Write(r.Saved.Value);
            b.Write(r.Home.X); b.Write(r.Home.Y); b.Write(r.Home.Z);
            // A saved transit resumes on the bow landing, never on a retracted ramp.
            var at=r.Crossing!=0 ? ShipView.Gate : r.Local;
            b.Write(at.X); b.Write(at.Z); b.Write(at.Y);
            b.Write(false); // legacy seating flag
        }
        town.Write(b);
        b.Write(helm.Station); b.Write(helm.Ramp); b.Write(helm.Lights); b.Write(helm.Follow);
        b.Write(helm.Cruise); b.Write(helm.FixedY);
        var crossing=crew.Values.Where(x=>x.Crossing!=0).ToArray();
        b.Write(crossing.Length);
        foreach(var r in crossing)
        {
            b.Write(r.Saved.Value); b.Write(r.Local.X); b.Write(r.Local.Y); b.Write(r.Local.Z);
        }
        b.Write(town.Terraces);
        town.WriteEnergy(b);
        b.Write(helm.BerthHeight);
        WriteLoose(b);
        b.Write(helm.FlightHeight);
    }

    public void Read(Stream stream)
    {
        barrels=[];
        barrelSites=null;
        seenBolts.Clear();
        currentBolts.Clear();
        using var b=new BinaryReader(stream,System.Text.Encoding.UTF8,true);
        int version=b.ReadInt32();
        if (version is <1 or >13) throw new InvalidDataException("Invalid flight format");
        oldBow=version<=6;
        oldFlat=version<8;
        oldSide=version<12;
        if (version>=5 && !b.ReadBoolean()) return;
        owner=new(b.ReadUInt64());
        if (version<5 && owner.IsNone) return;
        Vector3 Position() => new(b.ReadSingle(),b.ReadSingle(),b.ReadSingle());
        Vector3 Local()
        {
            var point=Deck.Point(b.ReadSingle(),b.ReadSingle());
            if (version>=6)
            {
                point.Y=b.ReadSingle();
                if (!float.IsFinite(point.Y) || point.Y is < -100 or > 1200) throw new InvalidDataException("Invalid floor height");
            }
            if (version<6 && Math.Abs(point.X) is >=200 and <=280 && point.Z is >536 and <=638)
                point.Y=16-64*Math.Clamp((point.Z-536)/90,0,1);
            return point;
        }
        var pos=Position();
        reland=false;
        if (version<=2)
        {
            var local=Local();
            float phase=b.ReadSingle();
            float arc=1-MathF.Cos(phase);
            helm.Reset(pos+new Vector3(120*MathF.Sin(phase),190+arc*42,120*arc),phase,190+arc*42);
            savedSeat=version==2 ? b.ReadString() : null;
            pending.Add(new(owner,pos,local,version==2 && b.ReadBoolean()));
        }
        else
        {
            helm.Reset(pos,b.ReadSingle(),b.ReadSingle(),b.ReadBoolean());
            savedSeat=b.ReadString();
            int count=b.ReadInt32();
            if ((uint)count>10000) throw new InvalidDataException("Invalid passenger count");
            for (int i=0;i<count;i++) pending.Add(new(new(b.ReadUInt64()),Position(),Local(),b.ReadBoolean()));
            town.Read(b);
            if (version>=4)
            {
                helm.Station=b.ReadBoolean() && helm.Landed;
                helm.Ramp=b.ReadBoolean() && helm.Landed;
                helm.Lights=b.ReadBoolean(); helm.Follow=b.ReadBoolean();
                helm.Cruise=b.ReadSingle(); helm.FixedY=b.ReadSingle();
                int n=b.ReadInt32();
                if ((uint)n>count) throw new InvalidDataException("Invalid gangway");
                for (int i=0;i<n;i++)
                {
                    var id=new LastingId(b.ReadUInt64());
                    var p=Position();
                    float limit=version>=5 ? ShipView.MaxLadder+1 : 410;
                    if (!(Vector3.DistanceSquared(p,ShipView.Gate)<limit*limit ||
                        Vector3.DistanceSquared(p,new Vector3(0,-48,-806))<300*300)) throw new InvalidDataException("Invalid transit");
                    transit.Add(id,p);
                }
                if (!(helm.Cruise>=10 && helm.Cruise<=Helm.MaxCruise && float.IsFinite(helm.FixedY)))
                    throw new InvalidDataException("Invalid ship controls");
            }
            else if (helm.Altitude<155) { reland=helm.Landed; helm.Landed=false; helm.Altitude=155; }
        }
        town.SetTerraces(version>=10 ? b.ReadInt32() : 0);
        if (version>=9) town.ReadEnergy(b);
        if (version>=11)
        {
            helm.BerthHeight=b.ReadSingle();
            if (!(helm.BerthHeight is >=Helm.Dock and <=Helm.MaxBerth)) throw new InvalidDataException("Invalid berth height");
            ReadLoose(b);
        }
        if (version>=13)
        {
            helm.FlightHeight=b.ReadSingle();
            if (!(helm.FlightHeight is >=Helm.Dock and <=Helm.MaxAltitude)) throw new InvalidDataException("Invalid flight height");
        }
        if (savedSeat=="") savedSeat=null;
        if (!float.IsFinite(helm.Position.LengthSquared()+helm.Yaw) || !(helm.Altitude>=65 && helm.Altitude<=Helm.MaxAltitude) ||
            pending.Any(r=>r.Id.IsNone || !float.IsFinite(r.Home.LengthSquared()) ||
                !InBounds(new(r.Local.X,r.Local.Z),town.Terraces) && !Hold.Below(r.Local) &&
                !(oldBow && Math.Abs(r.Local.X) is >=200 and <=280 && r.Local.Z is >536 and <=702) &&
                !(r.Local.Z is >-738 and < -596 && MathF.Abs(r.Local.X)<=376 && MathF.Abs(r.Local.Y-Deck.Height(r.Local.Z))<2) &&
                !(version>=6 && (town.SavedHigh(r.Local) || town.SavedStern(r.Local) || town.SavedOverhang(r.Local))))) throw new InvalidDataException("Invalid ship coordinates");
        restore=true;
    }

    // Ignore unrelated thrones, even when an old save has reused a site id.
    void RetireSeat(World w,string id)
    {
        var site=w.Buildings.Find(id);
        if (site is not {Record:"56107-Newwworld.mod",Complete:true,LevelPlacement:null,Parent:null,
            TownBuilt:false,Carried:null,Hibernated:false} || site.Owner!=w.Player.Faction ||
            site.CustomName!=$"Sky Fortress {owner.Value:X16}" ||
            !(Vector3.DistanceSquared(site.Position,helm.Pose.ToWorld(new(0,16,55)))<1)) return;
        foreach(var data in pending)
        {
            var actor=w.LastingIds.Find(data.Id);
            if (w.Characters.TryResolveNext(actor,out int i) && w.Characters.Cold(i) is {IsPlayer:true} c &&
                c.OperateSite==id) Meitou.Simulation.Player.PlayerOrders.Stop(w,i,c);
        }
        w.Buildings.Remove(site);
        log?.Invoke($"retired automatic chair {id}");
    }

    // The host may settle a lower-level passenger on the walkable roof
    // of the hold before the custom carrier floors have been published.
    // Require the original hull and an exact vertical projection onto it.
    internal static bool ProjectedOnDeck(Deck deck,Vector3 saved,Vector3 actual)
    {
        if (!Hold.Interior(saved) || !Deck.Inside(saved.X,saved.Z)) return false;
        var above=Deck.Point(saved.X,saved.Z);
        return above.Y==16 && Vector3.DistanceSquared(actual,deck.ToWorld(above))<=1;
    }

    // A stair has no native floor until the ship is registered. Accept
    // vertical settling only directly over the saved, verified side link.
    bool ProjectedOnSide(World w,Vector3 saved,Vector3 actual)
    {
        if (!Hold.OnSide(saved,oldSide) || !town.HasLadder(saved.X)) return false;
        var expected=helm.Pose.ToWorld(saved);
        if (Vector3.DistanceSquared(actual,expected with {Y=actual.Y})>1) return false;
        float y=actual.Y-helm.Position.Y;
        return Math.Abs(y-16)<=1 || Math.Abs(y+48)<=1 ||
            Deck.Inside(saved.X,saved.Z,default,town.Terraces) && Math.Abs(y-Deck.Height(saved.X,saved.Z))<=1 ||
            Math.Abs(actual.Y-w.Walkability.TerrainHeight(actual.X,actual.Z))<=1;
    }

    bool ProjectedOnHigh(World w,Vector3 saved,Vector3 actual)
    {
        if (saved.Y<=16 || !town.OccupiesHigh(saved)) return false;
        var at=helm.Pose.ToLocal(actual);
        if (Vector3.DistanceSquared(at with {Y=saved.Y},saved)>1 || at.Y>=saved.Y) return false;
        return Math.Abs(actual.Y-w.Walkability.TerrainHeight(actual.X,actual.Z))<1 ||
            Deck.Inside(at.X,at.Z) && Math.Abs(at.Y-16)<1 || town.OccupiesHigh(at);
    }

    void Restore(World w)
    {
        restore=false;
        active=true;
        town.Restore(w,helm.Pose);
        RestoreLoose(w);
        town.IndexWorld(w);
        if (reland) { helm.Order(w,ActionKind.Land,default); reland=false; }
        if (savedSeat!=null) RetireSeat(w,savedSeat);
        foreach (var data in pending)
        {
            var id=w.LastingIds.Find(data.Id);
            if (!w.Characters.TryResolveNext(id,out int slot) ||
                w.Characters.Cold(slot) is not { IsPlayer:true, Aboard:null } c)
            {
                log?.Invoke($"restore skipped {data.Id} (unavailable or already aboard)");
                continue;
            }
            var actual=w.Characters.Next[slot].Position;
            var expected=helm.Pose.ToWorld(transit.GetValueOrDefault(data.Id,data.Local));
            bool stern=town.HasHull && !transit.ContainsKey(data.Id) && town.RestoreStern(data.Local);
            var surface=data.Local with {Y=Deck.Height(data.Local.Z)};
            if (!(Vector3.DistanceSquared(actual,expected)<=400) &&
                !(stern && Vector3.DistanceSquared(actual,helm.Pose.ToWorld(surface))<=1))
            {
                if (!town.HasHull || transit.ContainsKey(data.Id) ||
                    !ProjectedOnDeck(helm.Pose,data.Local,actual) && !ProjectedOnSide(w,data.Local,actual) && !ProjectedOnHigh(w,data.Local,actual) &&
                    !ProjectedInRoom(w,c,helm.Pose,data.Local,actual))
                {
                    log?.Invoke($"restore skipped {data.Id} slot={id} expected={expected} actual={actual}");
                    continue;
                }
                log?.Invoke($"restore projected passenger {data.Id} slot={id} from={actual} to={expected}");
            }
            var at=stern ? surface : Deck.RefitRider(data.Local);
            if (stern) log?.Invoke($"restore stern stair passenger {data.Id} slot={id} from={data.Local} to={at}");
            if (oldSide) at=Hold.RefitSide(at);
            if (oldFlat) at=Hold.RefitWalk(at);
            if (oldBow && Math.Abs(at.X) is >=200 and <=280 && at.Z is >536 and <=638 && at.Y<15)
                at=at.Y<-16 ? new(MathF.CopySign(230,at.X),-48,620) : new(at.X,16,550);
            var r=new Rider(id,data.Id,data.Home,transit.ContainsKey(data.Id) ? ShipView.Gate : at);
            crew.Add(id,r);
            c.Aboard=r.Place;
        }
        RestorePatients(w);
        pending.Clear(); transit.Clear();
        if (crew.Count==0 && !town.HasHull) Empty(w);
        if (!active) return;
        log?.Invoke($"tick={w.Tick} restored crew={crew.Count} buildings={town.Count} {helm.Status}");
        savedSeat=null;
    }
}
