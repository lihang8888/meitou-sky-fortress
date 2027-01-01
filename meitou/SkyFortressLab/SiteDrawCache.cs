// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Simulation.Construction;

namespace SkyFortressLab;

// Render thread only. Cache geometry relative to the hull, never a previous
// tick's world transform, construction status, view floor or turret angle.
internal sealed class SiteDrawCache
{
    internal sealed class Entry(BuildingSnapshot site)
    {
        readonly string id=site.Id,record=site.Record;
        readonly Vector3 at=site.CarriedAt;
        readonly Quaternion turn=site.CarriedTurn;
        readonly bool hold=site.Carrier==Hold.Id;
        public readonly Matrix4x4 Local=Matrix4x4.CreateFromQuaternion(site.CarriedTurn)*
            Matrix4x4.CreateTranslation(site.CarriedAt);
        public readonly string Key="deck/"+site.Id;
        string? room,grate,rotor;
        public string Room=>room??="room/"+id;
        public string Grate=>grate??="grate/"+id;
        public string Rotor=>rotor??="rotor/"+id;
        string? sight,dial,bank,left,right;
        string[]? leds;
        public string Float=>sight??="float/"+id;
        public string Dial=>dial??="dial/"+id;
        public string Bank=>bank??="hold/bank/"+id;
        public string Impeller(int side)=>side<0 ? (left??="hold/rotor/"+id+"-1") : (right??="hold/rotor/"+id+"1");
        public string Led(int i)=>(leds??=new string[4])[i]??="hold/led/"+id+i;
        public bool Matches(BuildingSnapshot s)=>id==s.Id && record==s.Record &&
            hold==(s.Carrier==Hold.Id) && at==s.CarriedAt && turn==s.CarriedTurn;
    }

    // The host publishes immutable lists. Keep the list offsets for selection
    // of current state, and reuse entries when only the world pose changed.
    readonly List<(int Offset,Entry Part)> rows=[];
    IReadOnlyList<BuildingSnapshot>? source;
    public void Clear()
    {
        source=null;
        rows.Clear();
    }
    public List<(int Offset,Entry Part)> Prepare(IReadOnlyList<BuildingSnapshot> sites)
    {
        if (ReferenceEquals(source,sites)) return rows;
        int count=0;
        for(int i=0;i<sites.Count;i++)
        {
            var s=sites[i];
            if (!Hold.Ours(s.Carrier) || s.Destroyed || s.Record==ShipTown.Hull) continue;
            if (count==rows.Count) rows.Add((i,new Entry(s)));
            else
            {
                var row=rows[count];
                if (!row.Part.Matches(s)) rows[count]=(i,new Entry(s));
                else if (i!=row.Offset) rows[count]=(i,row.Part);
            }
            count++;
        }
        if (count<rows.Count) rows.RemoveRange(count,rows.Count-count);
        source=sites;
        return rows;
    }
}
