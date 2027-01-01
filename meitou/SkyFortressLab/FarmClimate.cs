// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Production;

namespace SkyFortressLab;

internal sealed partial class ShipTown
{
    // ProductionSystem.Create samples these once. Machine.MoveTo only
    // updates the spatial index. Use the very same map as this world.
    static readonly FieldInfo? resourceField=typeof(ProductionSystem).GetField("_resources",BindingFlags.NonPublic|BindingFlags.Instance);
    ResourceField? farmMap;
    bool checkedMap;
    readonly Dictionary<((int,int) Cell,float Height),float> fertility=[];

    sealed class FarmClimate(Machine machine)
    {
        public readonly Machine Machine=machine;
        public (int,int) Cell;
        public bool Inside;
        public float Height;
    }

    void RefreshFarm(World w,Mounted plot,Machine machine)
    {
        if (machine.Data.Farm is not { } crop) return;
        if (!checkedMap)
        {
            if (w.SystemOf<ProductionSystem>() is not { } production) return;
            checkedMap=true;
            farmMap=resourceField?.GetValue(production) as ResourceField;
            if (farmMap==null) log?.Invoke("Farm climate map unavailable, keeping native farm values");
        }
        if (farmMap==null) return;
        var p=machine.Position;
        var cell=WeatherAreas.CellOf(p.X,p.Z);
        // The native crop rule includes open roofs. Rain uses its own
        // shelter test and must never be inferred from the crop match.
        bool inside=machine.Data.InteriorFurniture && plot.Site.Parent!=null;
        bool moved=plot.Climate?.Machine!=machine || plot.Climate.Cell!=cell;
        if (plot.Climate?.Machine!=machine) plot.Climate=new(machine);
        var state=plot.Climate;
        if (moved || state.Inside!=inside)
        {
            machine.CropMatch=farmMap.CropMatch(crop,p.X,p.Z,inside);
            machine.WaterRate=crop.ConsumptionRate/MachineData.DaySeconds*farmMap.WaterUsage(p.X,p.Z);
            state.Cell=cell;
            state.Inside=inside;
        }
        if (moved || state.Height!=p.Y)
        {
            // Plots on one deck often share a map cell and altitude.
            var key=(cell,p.Y);
            if (!fertility.TryGetValue(key,out float soil))
                fertility[key]=soil=farmMap.Value(MachineData.GroundResource,p.X,p.Y,p.Z);
            machine.Yield=crop.FertilityFactor(soil);
            state.Height=p.Y;
        }
    }
}
