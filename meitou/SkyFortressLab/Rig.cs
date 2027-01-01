// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using M=System.Numerics.Matrix4x4;

namespace SkyFortressLab;

public sealed partial class Rig(string folder,Action<string>? report=null)
{
    readonly string mill=Path.GetFullPath(Path.Combine(folder,"..","..","..","..","data","buildings","windmill"));
    readonly List<ModMesh> meshes=[];
    internal readonly M[] Rotors=new M[8];
    internal const string Hub="100101-SkyFortressLab.mod", Blades="100103-SkyFortressLab.mod";
    // Dedicated FCS parts bind the same diffuse/normal atlas on every
    // moving segment. The ids are stable and never exposed for construction.
    internal static readonly Dictionary<string,string> Fittings=new()
    {
        ["FBSkyGuards"]="100130-SkyFortressLab.mod",["FBSkyApron"]="100132-SkyFortressLab.mod",
        ["FBSkyRunner"]="100134-SkyFortressLab.mod",["FBSkyShoe"]="100136-SkyFortressLab.mod",
        ["FBSkySocket"]="100138-SkyFortressLab.mod",["FBSkySlide"]="100140-SkyFortressLab.mod",
        ["FBSkySpar"]="100142-SkyFortressLab.mod",["FBSkyJack"]="100144-SkyFortressLab.mod",
        ["FBSkyPiston"]="100146-SkyFortressLab.mod",
        ["SightFloat"]="100224-SkyFortressLab.mod",["TapNeedle"]="100226-SkyFortressLab.mod",
        ["Header"]="100264-SkyFortressLab.mod",["CageLight"]="100266-SkyFortressLab.mod",
        ["Spark"]="100268-SkyFortressLab.mod",
        ["FBSkyCampBrace"]="100434-SkyFortressLab.mod",
        ["FBSkyPatchPlate"]="100426-SkyFortressLab.mod",
        ["FBSkyFence0"]="100420-SkyFortressLab.mod",["FBSkyFence1"]="100422-SkyFortressLab.mod",
        ["FBSkyFence2"]="100424-SkyFortressLab.mod",
        ["FBSkyTerrace"]="100280-SkyFortressLab.mod",
        ["FBSkyStrainer"]="100276-SkyFortressLab.mod",["FBSkyHose"]="100278-SkyFortressLab.mod",
        ["OilLine"]="100270-SkyFortressLab.mod",["DrumRack"]="100272-SkyFortressLab.mod",
        ["EngineFrame"]="100250-SkyFortressLab.mod",
        ["Condenser"]="100252-SkyFortressLab.mod",
        ["Reservoir"]="100254-SkyFortressLab.mod",
        ["Waterline"]="100256-SkyFortressLab.mod",
        ["GalleryDesk"]="100258-SkyFortressLab.mod",
        ["Conduit"]="100260-SkyFortressLab.mod",
        ["Lockers"]="100262-SkyFortressLab.mod",
        ["PipeBridge"]="100230-SkyFortressLab.mod",
        ["GalleryRail"]="100232-SkyFortressLab.mod",
        ["PitStair"]="100234-SkyFortressLab.mod",
        ["Sill"]="100236-SkyFortressLab.mod",
        ["Baffle"]="100238-SkyFortressLab.mod",
        ["ServiceRack"]="100240-SkyFortressLab.mod",
        ["CellVault"]="100242-SkyFortressLab.mod",
        ["FilterPlant"]="100244-SkyFortressLab.mod",
        ["ExhaustBank"]="100246-SkyFortressLab.mod",
        ["PitFeed"]="100248-SkyFortressLab.mod",
        ["HullLiner"]="100286-SkyFortressLab.mod",["HullServices"]="100288-SkyFortressLab.mod",
        ["SideSpan"]="100290-SkyFortressLab.mod",
        ["HoldFloor"]="100170-SkyFortressLab.mod",["EngineRoom"]="100172-SkyFortressLab.mod",
        ["FlightSteps"]="100174-SkyFortressLab.mod",["SideFoot"]="100176-SkyFortressLab.mod",
        ["Bulkhead"]="100178-SkyFortressLab.mod",["Impeller"]="100180-SkyFortressLab.mod",
        ["GunLens"]="100292-SkyFortressLab.mod",["BallRotor"]="100436-SkyFortressLab.mod",
        ["Indicator"]="100182-SkyFortressLab.mod",["Skylight"]="100184-SkyFortressLab.mod",
        ["Blanking"]="100186-SkyFortressLab.mod",["BowApron"]="100188-SkyFortressLab.mod"
    };
    readonly List<ModMesh> loose=[];
    readonly Dictionary<int,string> railKeys=[];
    internal int VisibleRails=>railKeys.Count;
    internal int LooseRails {get;private set;}
    readonly Dictionary<string,string> fittingPaths=new(StringComparer.Ordinal);
    bool failed;
    readonly List<WorldLight> lights=[];
    readonly Dictionary<string,string> paths=new();
    float phase,splitPhase,turn,engine,clock;
    Vector2? lastWaypoint;
    float waypointAge;
    void Part(string name,M pose)
    {
        if (!paths.TryGetValue(name,out var file))
        {
            paths[name]=file=name.StartsWith("windmill",StringComparison.Ordinal)
                ? Path.Combine(mill,name+".mesh") : Path.Combine(folder,"FBSky"+name+".mesh");
            if (Fittings.TryGetValue("FBSky"+name,out var model)) fittingPaths[file]=model;
        }
        meshes.Add(new(file,pose));
    }
    static M T(float x,float y,float z)=>M.CreateTranslation(x,y,z);
    static M S(float x,float y,float z)=>M.CreateScale(x,y,z);

    public IReadOnlyList<ModMesh> Animate(Deck deck,ShipView s,float dt)
    {
        meshes.Clear();
        railKeys.Clear();
        var parent=deck.Transform;
        clock=(clock+dt)%(MathF.Tau*10);
        float demand=s.Parked || s.Moor>0 || s.Fold>0 ? 0 : s.TurnDemand;
        turn+=(demand-turn)*(1-MathF.Exp(-dt*3.2f));
        float rate=s.Station ? 2.2f : s.Parked ? .14f : 3.3f+Math.Abs(s.Speed)*.045f+Math.Abs(s.Vertical);
        phase=(phase+dt*rate)%MathF.Tau;
        // Integrate the differential. A change of thrust must never reset blade angle.
        splitPhase=(splitPhase+dt*rate*.36f*turn)%MathF.Tau;
        engine=(engine+dt*5)%MathF.Tau;
        Part("Guards",parent);
        foreach(var (y,pose) in s.Sky.Struts)
            if (!DeckPlacement.HiddenHigh(y)) Part("CampBrace",pose*parent);
        foreach(var (pieceAt,angle) in s.Sky.Patches)
            if (!DeckPlacement.HiddenHigh(pieceAt.Y)) Part("PatchPlate",M.CreateRotationY(angle)*M.CreateTranslation(pieceAt)*parent);
        foreach(var (at,yaw,variant,scale,key) in s.Sky.Rails)
            if (!DeckPlacement.HiddenHigh(at.Y))
            {
                railKeys.Add(meshes.Count,key);
                Part(variant==0 ? "Fence0" : variant==1 ? "Fence1" : "Fence2",S(scale,1,1)*M.CreateRotationY(yaw)*M.CreateTranslation(at)*parent);
            }
        if ((s.Terraces&1)!=0) Part("Terrace",M.CreateRotationY(MathF.PI)*parent);
        if ((s.Terraces&2)!=0) Part("Terrace",parent);
        // First slide the root outboard. Raise the truss only once it
        // clears the envelope, then level the nacelle on the top bearing.
        float slide=Ease(s.Fold/.72f),raise=Ease((s.Fold-.24f)/.76f);
        float tilt=raise*MathF.PI/2;
        for (int i=0;i<4;i++)
        {
            int side=i%2==0 ? -1 : 1;
            float z=i<2 ? -297 : 297;
            float elbow=side*(822+148*slide);
            float dx=side*144*MathF.Cos(tilt),dy=144*MathF.Sin(tilt);
            var flip=M.CreateRotationY(side<0 ? MathF.PI : 0);
            Part("Socket",flip*T(side*782,56,z)*parent);
            Part("Slide",flip*T(elbow,56,z)*parent);
            Part("Spar",M.CreateRotationZ(side*(tilt-MathF.PI/2))*T(elbow,56,z)*parent);
            for (int j=-1;j<=1;j+=2)
            {
                var root=new Vector3(elbow-side*48,40,z+j*15);
                var tip=new Vector3(elbow+dx*63/144,56+dy*63/144,z+j*15);
                var align=M.CreateRotationZ(-MathF.Atan2(tip.X-root.X,tip.Y-root.Y));
                Part("Jack",align*M.CreateTranslation(root)*parent);
                Part("Piston",align*M.CreateTranslation(tip)*parent);
            }
            // Along +Y at hover, easing toward +Z in cruise. Use actual
            // velocity to follow the hull's acceleration and braking.
            float forward=Ease(Math.Abs(s.Speed)/Helm.MaxCruise);
            float lean=s.Speed>=0 ? 82*forward : -28*Ease(-s.Speed/30);
            // Positive yaw pushes the port fans forward, starboard aft.
            if (!s.Parked && s.Fold==0) lean=Math.Clamp(lean-side*turn*25,-42,87);
            float pitch=(1-raise)*(90-lean)*MathF.PI/180;
            var hub=M.CreateScale(1.12f)*M.CreateRotationX(-pitch)*T(elbow+dx,56+dy,z)*parent;
            Rotors[2*i]=hub;
            Rotors[2*i+1]=M.CreateRotationZ(-side*phase+splitPhase+i*.37f)*T(0,0,17)*hub;
        }
        DrawBerth(parent,s);
        DrawIntakes(parent,s);
        DrawStair(parent,s,deck);
        return meshes;
    }

    // VehicleViewport::ComputeWaypointVisual, adapted to the mesh host
    // (RGB only). Taper geometry on arrival in place of alpha blending.
    internal (Vector3 Tint,IReadOnlyList<ModMesh> Parts)? Waypoint(ShipView s,Vector3 eye,float dt)
    {
        meshes.Clear();
        if (s.Goal is not { } g || !float.IsFinite(g.LengthSquared()))
        { lastWaypoint=null; return null; }
        Vector2 point=new(g.X,g.Z);
        waypointAge=lastWaypoint==point ? waypointAge+dt : 0;
        lastWaypoint=point;
        float remaining=Vector2.Distance(point,new(s.Position.X,s.Position.Z));
        float fade=Ease((remaining-8)/20);
        if (fade<.01f) return null;
        float distance=Vector3.Distance(eye,g);
        float pulse=Math.Max(0,1-waypointAge/.45f);
        pulse*=pulse;
        float size=Math.Clamp(.55f+.00055f*distance,.65f,7.5f)*(1+.25f*pulse)*fade;
        float ring=size*(1+.25f*pulse);
        float radius=Math.Clamp(.22f+.00018f*distance,.28f,2.2f)*(1+.30f*pulse)*fade;
        float height=Math.Clamp(s.Position.Y+80-g.Y,240,4500)*fade;
        float bob=(.35f+(.5f+.5f*MathF.Sin(clock*4.4f))*1.35f)*size;
        var anchor=M.CreateTranslation(g+Vector3.UnitY*.6f);
        Part("WaypointRing",S(ring,size,ring)*M.CreateRotationY(-.7f*clock)*T(0,.15f*Math.Min(size,2),0)*anchor);
        Part("WaypointArrow",M.CreateScale(size)*M.CreateRotationY(1.7f*clock)*T(0,bob,0)*anchor);
        Part("Cable",S(radius/1.25f,height,radius/1.25f)*anchor);
        return (new(.30f+.42f*pulse,.94f+.05f*pulse,1),meshes);
    }

    static readonly string[] rotorKeys=Enumerable.Range(0,8).Select(i=>"rotor/"+i).ToArray();
    static readonly string[] lampKeys=Enumerable.Range(0,64).Select(i=>"sky"+i).ToArray();
    readonly List<string> fittingKeys=[];
    string FittingKey(int slot)
    {
        if (slot==fittingKeys.Count) fittingKeys.Add("fitting/"+slot);
        return fittingKeys[slot];
    }
    public void Draw(ModMeshes output,Deck deck,ShipView s,WorldSnapshot snapshot,float dt,bool cut,Vector3 eye,Vector3 focus,float visualDt)
    {
        Animate(deck,s,dt);
        lightTime=(lightTime+Math.Clamp(visualDt,0,.1f))%96;
        DrawHold(output,deck,s,snapshot,cut,deck.ToLocal(eye),deck.ToLocal(focus));
        for(int i=0;i<Rotors.Length;i++)
        {
            bool blade=(i&1)!=0;
            if (output.DrawBuilding(rotorKeys[i],blade ? Blades : Hub,Rotors[i],null,Deck.Id)) continue;
            Part(blade ? "windmill03_blades_5" : "windmill03_head",Rotors[i]);
            if (!failed) report?.Invoke($"Rotor material binding failed for part {i}, using loose mesh.");
            failed=true;
        }
        loose.Clear();
        LooseRails=0;
        int slot=0;
        for(int i=0;i<meshes.Count;i++)
        {
            var mesh=meshes[i];
            if (fittingPaths.TryGetValue(mesh.Mesh,out var record) &&
                output.DrawBuilding(railKeys.TryGetValue(i,out var key) ? key : FittingKey(slot++),record,mesh.Transform,null,Deck.Id)) continue;
            if (railKeys.ContainsKey(i)) LooseRails++;
            loose.Add(mesh);
        }
        if (loose.Count>0) output.Draw("airship-rig",loose,null,Deck.Id);
        if (!cut && Waypoint(s,eye,visualDt) is { } marker) output.Draw("destination",marker.Parts,marker.Tint);
        lights.Clear();
        if (cut || s.OpenWindows.AsSpan().ContainsAnyExcept(0))
        {
            GalleryLamps(deck,s.Lights);
            if (!cut && s.Lights) WindowLamps(output,lights,deck,s.OpenWindows,deck.ToLocal(focus));
        }
        if (!s.Lights)
        {
            output.Lamps(lights);
            return;
        }
        void Lamp(float x,float y,float z,float a,float b)
        {
            var direction=Vector3.Transform(Vector3.Normalize(new Vector3(a,-1,b)),deck.Rotation);
            lights.Add(new WorldLight(deck.ToWorld(new(x,y,z)),new(1,.81f,.54f),1.5f,480,
                WorldLightType.Spot,direction,.35f,.83f,1,WorldLightEffect.None,WorldLightRule.Night,
                false,0,lampKeys[lights.Count],"sky",lampKeys[lights.Count],true));
        }
        if (!cut) for(int side=-1;side<=1;side+=2)
        {
            for(int i=-1;i<=1;i++) Lamp(side*505,-50,i*310,side,0);
            for(int z=-1;z<=1;z+=2) Lamp(side*505,-50,z*605,side,z);
            for(int i=-1;i<=1;i++) Lamp(i*(side>0 ? 320 : 200),-50,side*626,0,side);
            Lamp(side*414,-58,-804,side,-1);
            Lamp(side*160,-58,-806,0,-1);
        }
        if (cut)
            foreach(var seat in Hold.Seats)
            {
                if (seat.NodeType==Hold.Node(Hold.Door)) continue;
                string key="service/"+seat.Position.X+"/"+seat.Position.Z;
                lights.Add(new WorldLight(deck.ToWorld(seat.Position+new Vector3(0,52,-48)),
                    new(1,.73f,.42f),1.15f,86,WorldLightType.Spot,-Vector3.UnitY,.55f,1.26f,1,
                    WorldLightEffect.None,WorldLightRule.WhenBuildingOn,false,0,key,"sky",key,true));
            }
        if (!cut && s.PoweredGuns.Length!=0) for(int i=0;i<snapshot.Characters.Count;i++)
        {
            if (snapshot.Characters[i].Turret is not { } gun || !s.PoweredGuns.Contains(gun.Key)) continue;
            foreach(var (offset,part) in DrawCache.Prepare(snapshot.Buildings))
            {
                var site=snapshot.Buildings[offset];
                if (site.Id!=gun.Key || site.Carrier!=Deck.Id || !BallTurret.IsGun(site.Record) || !site.Complete) continue;
                GunLights(output,lights,site.Id,site.Record,part.Local*deck.Transform,gun.Angles);
                break;
            }
        }
        output.Lamps(lights);
    }

    internal static void GunLights(ModMeshes output,List<WorldLight> lamps,string id,string record,M mount,float[]? angles)
    {
        // Light the outside of the glass. A light at the centre of the
        // solid insert cannot illuminate the visible faces of its own cage.
        string desk="desk-bulb/"+id, lens="gun-lens/"+id;
        output.DrawBuilding(desk,Fittings["Indicator"],
            M.CreateScale(1.35f,.74f,.75f)*M.CreateTranslation(ShipLighting.Bulb)*mount,null,Deck.Id);
        lamps.Add(ShipLighting.Desk(id,mount) with {
            Position=Vector3.Transform(ShipLighting.Bulb+new Vector3(0,-1.5f,-2),mount),
            Intensity=2.4f,Radius=82,PlacementId=Deck.ModId+"/"+desk,Rule=WorldLightRule.WhenBuildingOn});
        var cradle=BarrelDrive.Cradle(record,mount,angles);
        var glass=T(0,7.45f,3.61f)*cradle;
        output.DrawBuilding(lens,Fittings["GunLens"],glass,null,Deck.Id);
        var forward=Vector3.TransformNormal(Vector3.UnitZ,cradle);
        var lamp=new WorldLight(glass.Translation+forward*2,new(1,.77f,.46f),3.5f,620,
            WorldLightType.Spot,forward,.18f,.48f,1,WorldLightEffect.None,
            WorldLightRule.WhenBuildingOn,false,0,"harpoon/"+id,"sky",Deck.ModId+"/"+lens,true);
        lamps.Add(lamp);
        lamps.Add(lamp with {LightId="rim/"+id,Type=WorldLightType.Point,Radius=34,Intensity=2.2f});
    }
}
