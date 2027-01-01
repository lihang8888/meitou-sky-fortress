// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections;
using System.Numerics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Data.Ogre;
using Meitou.Game.Host;
using Meitou.Modding;
using Meitou.Simulation;
using SkyFortressLab;

static class RoomVisualChecks
{
    // Exercise native Resolve and the static shadow pass without a graphics
    // device. Seed one textureless land material instead of uploading to GPU.
    static void RampMaterials(GameDatabase db,string house,object decoder,Func<PlacedMesh,string> meshKey)
    {
        const string space="Meitou.Game.Rendering.Objects.";
        Type T(string name)=>typeof(ModMeshes).Assembly.GetType(space+name,true)!;
        object Bare(string name)=>RuntimeHelpers.GetUninitializedObject(T(name));
        object New(string name)=>Activator.CreateInstance(T(name),true)!;
        void Set(object o,string name,object value)=>AccessTools.Field(o.GetType(),name).SetValue(o,value);
        object Field(object o,string name)=>AccessTools.Field(o.GetType(),name).GetValue(o)!;
        var renderer=T("WorldObjectRenderer");
        var resolve=AccessTools.Method(renderer,"Resolve");
        var draws=AccessTools.Method(renderer,"PrepareDraws");
        foreach(string record in new[]{"4078-D-TwoStorey.mod","4028-TwoStorey.mod"})
        {
            // Forgotten Buildings adds this piece. Exercise the same empty
            // geometry case with a synthetic GPU mesh on base-only installs.
            var shell=WorldObjectLayout.Building(db,db.Find(record)!,house,Vector3.Zero,Quaternion.Identity,
                new BuildingState{WithInterior=true}).Single(p=>p.MeshPath.EndsWith("_BASE.mesh",StringComparison.OrdinalIgnoreCase));
            var ramp=shell with {MeshPath=shell.MeshPath.Replace("_BASE.mesh","_Transparent_Ramp.mesh",StringComparison.OrdinalIgnoreCase)};
            var land=ramp with {PlacementId="town"};
            var deckKey=meshKey(ramp);
            var landKey=meshKey(land);
            object Decode(string key)=>AccessTools.Method(decoder.GetType(),"Decode").Invoke(decoder,[key,false,1,true,0f,false,1f])!;
            object deckGpu=New("GpuObjectMesh");
            if (((AssetLocator)Field(decoder,"<assets>P")).Find(landKey)!=null)
            {
                var clipped=Decode(deckKey);
                int Parts(object d)=>((ICollection)AccessTools.Property(d.GetType(),"Prepared").GetValue(d)!).Count;
                if (Parts(clipped)!=0 || Parts(Decode(landKey))!=1) throw new Exception("ramp clipping "+record);
                deckGpu=AccessTools.Method(decoder.GetType(),"Prepare").Invoke(decoder,[clipped])!;
            }
            var landGpu=New("GpuObjectMesh");
            var part=New("GpuObjectPart");
            Set(part,"Count",new[]{3});
            ((IList)AccessTools.Property(landGpu.GetType(),"Parts").GetValue(landGpu)!).Add(part);
            var materials=Array.CreateInstance(T("ObjectPartMaterial"),1);
            materials.SetValue(Bare("ObjectPartMaterial"),0);
            var landSet=Activator.CreateInstance(T("ObjectMaterialSet"),[materials])!;
            var key=land.Material is { } spec ? (landKey.ToLowerInvariant(),"spec",spec.StringId) :
                (landKey.ToLowerInvariant(),land.Source.StringId,land.Owner.StringId);
            foreach(bool deckFirst in new[]{true,false})
            {
                var scene=Bare("WorldObjectRenderer");
                var sets=(IDictionary)Activator.CreateInstance(AccessTools.Field(renderer,"_materialSets").FieldType)!;
                Set(scene,"_materialSets",sets);
                var stream=Bare("ObjectStreamer");
                Set(stream,"<Kept>k__BackingField",Array.Empty<Vector3>());
                Set(scene,"_streamer",stream);
                Set(scene,"_loadingBuildings",Activator.CreateInstance(AccessTools.Field(renderer,"_loadingBuildings").FieldType,true)!);
                object Resolve(PlacedMesh placed,string path,object gpu)
                {
                    var instance=New("ObjectStreamer+Instance");
                    var mesh=Bare("ObjectMesh");
                    Set(mesh,"Gpu",gpu); Set(mesh,"Key",path);
                    Set(instance,"Mesh",mesh); Set(instance,"Placed",placed);
                    Set(instance,"Appeared",Environment.TickCount64); Set(instance,"Left",Environment.TickCount64);
                    if (resolve.Invoke(scene,[instance]) is not true) throw new Exception("ramp unresolved");
                    return Field(instance,"Materials");
                }
                if (deckFirst) Resolve(ramp,deckKey,deckGpu);
                if (!sets.Contains(key)) sets.Add(key,landSet);
                var normal=Resolve(land,landKey,landGpu);
                var trimmed=Resolve(ramp,deckKey,deckGpu);
                var batch=New("WorldObjectRenderer+Batch");
                Set(batch,"Mesh",landGpu); Set(batch,"Materials",normal);
                var active=(IList)Activator.CreateInstance(AccessTools.Field(renderer,"_active").FieldType)!;
                active.Add(batch);
                Set(scene,"_active",active); Set(scene,"_depthPass",true);
                Set(scene,"_draws",Array.CreateInstance(T("WorldObjectRenderer+ObjDraw"),256));
                draws.Invoke(scene,[new Meitou.Game.Rendering.Terrain.WorldRenderOptions(),false]);
                if (sets.Count!=2 || normal!=landSet || trimmed==normal || (int)Field(scene,"_drawCount")!=1 ||
                    Resolve(ramp,deckKey,deckGpu)!=trimmed || Resolve(land,landKey,landGpu)!=normal)
                    throw new Exception("ramp material cache collision "+record);
            }
        }
        Console.WriteLine("PASS clipped deck ramps, land shadow draws and cache reuse in both load orders, two houses");
    }

    static void SharedCut()
    {
        // Two materials share a diagonal. The clipped corner on that edge
        // should appear once and both UV streams must follow the same cut.
        var v=new OgreVertexData{VertexCount=4};
        v.Elements.Add(new(0,OgreVertexElementType.Float3,OgreVertexSemantic.Position,0,0));
        v.Elements.Add(new(1,OgreVertexElementType.Float2,OgreVertexSemantic.TextureCoordinates,0,0));
        static byte[] Bytes(params float[] a)=>a.SelectMany(BitConverter.GetBytes).ToArray();
        v.Buffers[0]=new(12,Bytes(0,-2,0, 2,-2,0, 2,0,0, 0,0,0));
        v.Buffers[1]=new(8,Bytes(0,0, 1,0, 1,1, 0,1));
        using var mesh=new OgreMesh{SharedVertexData=v};
        foreach(var indices in new uint[][]{[0,1,2],[0,2,3]})
            mesh.SubMeshes.Add(new OgreSubMesh{UseSharedVertices=true,Indices=new(false,indices),
                Operation=OgreOperationType.TriangleList});
        DeckFoundations.Trim(mesh);
        var pts=v.ReadPositions()!;
        var uv=v.ReadFloats(v.Elements[1]);
        var corners=mesh.TriangleCorners();
        if (pts.Length!=5 || corners.Length!=9 || !pts.Contains(new(1,-1,0)) ||
            pts.Where((p,i)=>p.X!=2*uv[2*i] || p.Y!=2*uv[2*i+1]-2).Any() ||
            corners.Chunk(3).Any(t=>Vector3.Cross(t[1]-t[0],t[2]-t[0]).Z<=0))
            throw new Exception("shared foundation seam, winding or texture coordinates");
        Console.WriteLine("PASS clipped shared mesh preserves both materials, UVs and winding");
    }

    static void StepFloors(object view,WorldSnapshot snapshot,ShipView ship)
    {
        var player=RuntimeHelpers.GetUninitializedObject(DeckPlacement.Player.FieldType);
        var type=view.GetType();
        var number=AccessTools.Field(type,"ViewedFloorValue");
        var min=AccessTools.Field(type,"_minFloor");
        int Read()=>(int)number.GetValue(view)!;
        var step=AccessTools.Method(type,"StepFloor").CreateDelegate<Action<int>>(view);
        var controls=AccessTools.Property(player.GetType(),"Floor");
        (Func<int>,Action<int>,Func<(int,int)>) native=(Read,step,() => ((int)min.GetValue(view)!,3));
        controls.SetValue(player,native);
        var bridge=new Bridge(_=>throw new Exception("floor changed simulation"),()=>0);
        var pose=new Deck(ship.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,ship.Yaw));
        bridge.Sync(snapshot,[],pose);
        if (!ShipFloors.Bind(player,bridge) || !ShipFloors.Bind(player,bridge)) throw new Exception("native floor binding");
        var (display,arrow,bounds)=((Func<int>,Action<int>,Func<(int,int)>))controls.GetValue(player)!;
        void Focus(Vector3 local,bool drag=false,CharacterId? follow=null)
        {
            var target=pose.ToWorld(local);
            bridge.LocateShip(pose,target+Vector3.UnitY*900,target,follow,drag);
        }
        void Check(int expected,int bottom= -1)
        {
            if (display()!=expected || bounds()!=(bottom,3) || Read()!=(bridge.Cutaway ? 0 : expected))
                throw new Exception($"floor display={display()} native={Read()} bounds={bounds()} expected={expected}/{bottom}");
        }
        Focus(new(380,16,240));
        Check(0);
        step(1); Check(1);
        arrow(-1); Check(0);
        arrow(-1); Check(-1);
        step(-1); Check(-1);
        Focus(new(1700,-300,0)); Check(0,0);
        step(1); Check(1,0);
        step(-1); Check(0,0);
        Focus(new(40,-48,-65)); Check(-1);
        arrow(1); Check(0);
        arrow(-1); Check(-1);
        if (bridge.Drive || bridge.Camera.Level!=-48 || bridge.Camera.Mode!=DeckCamera.Lens.Free)
            throw new Exception("section seized free lens");
        step(1); Check(0);
        if (bridge.Cutaway || bridge.Camera.Level!=16) throw new Exception("return skipped main deck");
        Focus(new(0,16,0),true);
        step(-1); Check(0,0);
        Focus(new(0,-300,0));
        step(-1); Check(-1);
        Focus(new(0,-300,0),true);
        arrow(1); Check(-1);
        Focus(new(0,-300,0));
        arrow(1); Check(0);
        Focus(new(0,-300,0),follow:new CharacterId(887,1));
        step(-1); Check(0,0);
        Focus(new(1600,16,0));
        step(-1); Check(0,0);
        min.SetValue(view,-2);
        Focus(new(0,16,0));
        step(-1); Check(-1,-2);
        if (bridge.Cutaway) throw new Exception("real basement intercepted");
        step(1);
        min.SetValue(view,0);
        Console.WriteLine("PASS parked free camera, native floor keys and arrows, drag guard, ground follow, distant lens and basement");
    }

    // Exercise the real 0.51 layout, floor cuts and mod mesh cache without a GPU.
    public static void Run(GameDatabase db,Meitou.Content.GameInstall install,World world,string id)
    {
        var snapshot=world.Snapshot;
        var site=snapshot.Buildings.Single(s=>s.Id==id);
        var draws=new SiteDrawCache();
        var firstEntry=draws.Prepare([site]).Single().Part;
        var moved=site with {Position=site.Position+new Vector3(123,57,420),Complete=!site.Complete};
        var match=draws.Prepare([site with {Carrier=null},moved]).Single();
        if (match.Offset!=1 || match.Part!=firstEntry || firstEntry.Key!="deck/"+id || firstEntry.Room!="room/"+id)
            throw new Exception("world motion or completion invalidated geometry");
        var changed=moved with {CarriedAt=new(18,32,185),CarriedTurn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,.85f)};
        var edited=draws.Prepare([changed]).Single().Part;
        if (edited==firstEntry || edited.Local!=Matrix4x4.CreateFromQuaternion(changed.CarriedTurn)*
            Matrix4x4.CreateTranslation(changed.CarriedAt)) throw new Exception("stale local attachment");
        var replacement=draws.Prepare([changed with {Record=ShipTown.Tap}]).Single().Part;
        if (replacement==edited || replacement.Dial!="dial/"+id ||
            draws.Prepare([changed with {Destroyed=true}]).Count!=0 ||
            draws.Prepare([site]).Single().Part==firstEntry) throw new Exception("retired draw key");
        draws.Clear();
        if (draws.Prepare([site]).Single().Part==firstEntry) throw new Exception("cross-world render cache");
        Console.WriteLine("PASS local draw cache, state-only change, move, remount, replace, retire and reload");
        var ship=snapshot.Extra<ShipView>()!;
        if (!ship.Houses.Contains(id)) throw new Exception("house unavailable before navigation");
        var game=typeof(ModMeshes).Assembly;
        Type TypeOf(string name)=>game.GetType(name,true)!;
        var host=RuntimeHelpers.GetUninitializedObject(TypeOf("Meitou.Game.GameHost"));
        var scene=Activator.CreateInstance(TypeOf("Meitou.Game.Rendering.Frame.WorldScene"))!;
        AccessTools.Field(scene.GetType(),"Database").SetValue(scene,db);
        AccessTools.Field(host.GetType(),"Scene").SetValue(host,scene);
        var session=RuntimeHelpers.GetUninitializedObject(typeof(WorldSession));
        AccessTools.Property(typeof(WorldSession),"World").SetValue(session,world);
        AccessTools.Field(host.GetType(),"Session").SetValue(host,session);
        var view=Activator.CreateInstance(TypeOf("Meitou.Game.Host.WorldSync.InteriorView"),host)!;
        var floors=(Dictionary<string,int>)AccessTools.Field(view.GetType(),"InteriorFloors").GetValue(view)!;
        var renderer=RuntimeHelpers.GetUninitializedObject(TypeOf("Meitou.Game.Rendering.Objects.WorldObjectRenderer"));
        AccessTools.Property(renderer.GetType(),"InteriorView").SetValue(renderer,floors);
        var hidden=AccessTools.Method(renderer.GetType(),"InteriorHidden");
        bool Visible(PlacedMesh p)=>!(bool)hidden.Invoke(renderer,[p])!;
        var owner=Activator.CreateInstance(TypeOf("Meitou.Modding.ModMeshHost"))!;
        AccessTools.Property(owner.GetType(),"Host").SetValue(owner,host);
        var meshes=(ModMeshes)AccessTools.Constructor(typeof(ModMeshes),[owner.GetType(),typeof(string)]).Invoke([owner,Deck.ModId]);
        var cache=(IDictionary)AccessTools.Field(owner.GetType(),"_made").GetValue(owner)!;
        PlacedMesh[]? first=null;
        foreach(int level in new[]{0,1,0})
        {
            floors.Clear();
            AccessTools.Field(view.GetType(),"_maxFloor").SetValue(view,3);
            AccessTools.Field(view.GetType(),"ViewedFloorValue").SetValue(view,level);
            AccessTools.Method(view.GetType(),"ShowViewedFloor").Invoke(view,null);
            if (floors.GetValueOrDefault(id,-1)!=level || !CabinDrawing.Draw(meshes,site,Matrix4x4.Identity,snapshot))
                throw new Exception("missing floor entry or house");
            var made=cache.Values.Cast<object>().Single();
            var parts=(PlacedMesh[])AccessTools.Property(made.GetType(),"Meshes").GetValue(made)!;
            first??=parts;
            if (!ReferenceEquals(first,parts) || !parts.Any(p=>p.Interior && Visible(p)) ||
                !parts.Any(p=>p.DoorIndex==0 && Visible(p)) ||
                parts.Any(p=>p.DoorIndex<0 && !p.IsBottomFloor && p.Floor>level && Visible(p)) ||
                level==1 && !parts.Any(p=>p.Floor==1 && p.DoorIndex<0 && Visible(p)))
                throw new Exception("unstable house or incorrect native floor cut "+level);
        }
        SharedCut();
        DeckFoundations.Observe(snapshot);
        var cacheType=TypeOf("Meitou.Game.Rendering.Objects.ObjectMeshCache");
        var decoder=RuntimeHelpers.GetUninitializedObject(cacheType);
        AccessTools.Field(cacheType,"<assets>P").SetValue(decoder,new Meitou.Data.Ogre.AssetLocator(install));
        var decode=AccessTools.Method(cacheType,"Decode");
        var meshesField=AccessTools.Field(cacheType,"_meshes");
        meshesField.SetValue(decoder,Activator.CreateInstance(meshesField.FieldType));
        var streamerType=TypeOf("Meitou.Game.Rendering.Objects.ObjectStreamer");
        var streamer=RuntimeHelpers.GetUninitializedObject(streamerType);
        AccessTools.Field(streamerType,"<meshes>P").SetValue(streamer,decoder);
        var make=AccessTools.Method(streamerType,"Make");
        var zone=Activator.CreateInstance(make.GetParameters()[2].ParameterType);
        string RenderKey(PlacedMesh part)
        {
            var instance=make.Invoke(streamer,[part,false,zone])!;
            var mesh=AccessTools.Field(instance.GetType(),"Mesh").GetValue(instance)!;
            return (string)AccessTools.Field(mesh.GetType(),"Key").GetValue(mesh)!;
        }
        RampMaterials(db,id,decoder,RenderKey);
        float Lowest(string key)
        {
            var model=decode.Invoke(decoder,[key,false,1,true,0f,false,1f])!;
            return ((Vector3)AccessTools.Field(model.GetType(),"Min").GetValue(model)!).Y;
        }
        foreach(string suffix in new[]{"_BASE.mesh","Exterior[Steps].mesh"})
        {
            var piece=first!.Single(p=>p.MeshPath.EndsWith(suffix,StringComparison.OrdinalIgnoreCase));
            var key=RenderKey(piece);
            var land=RenderKey(piece with {PlacementId="land"});
            if (land!=piece.MeshPath || key==land || Lowest(key)<-1.01f || Lowest(land)>-50)
                throw new Exception("foundation clipping "+piece.MeshPath+" key="+key);
            var assets=new Meitou.Data.Ogre.AssetLocator(install);
            Vector3[] Points(string meshKey)
            {
                using var mesh=Meitou.Data.Ogre.OgreMeshReader.ReadFile(assets.Find(meshKey)!,true);
                return mesh.TriangleCorners();
            }
            var original=Points(land);
            var trimmed=Points(key);
            if (!original.Any(p=>p.Y< -50) || !original.Any(p=>p.Y>5) ||
                trimmed.Min(p=>p.Y)!=DeckFoundations.Bottom ||
                trimmed.Chunk(3).Any(t=>t.All(p=>p.Y==DeckFoundations.Bottom)) ||
                !original.Where(p=>p.Y>DeckFoundations.Bottom).ToHashSet().SetEquals(trimmed.Where(p=>p.Y>DeckFoundations.Bottom)) ||
                !original.SequenceEqual(Points(land))) throw new Exception("deck vertex heights "+key);
        }
        Console.WriteLine("PASS native mesh decoder clips deck Stationhouse foundation and steps, original land meshes intact");
        var setHidden=AccessTools.Method(view.GetType(),"SetHiddenCarriers");
        var show=AccessTools.Method(view.GetType(),"ShowViewedFloor");
        // FloorAboveViewed looks up the result of ViewedAt in InteriorFloors.
        // An occupied house can still be in any of these lists in a cutaway.
        var room=InteriorVolume.For(db,db.Find(site.Record)!,id,site.Position,site.Rotation,new InteriorCollisions(install))!;
        var occupant=site.Position+Vector3.UnitY*94;
        var viewedAt=AccessTools.Method(view.GetType(),"ViewedAt");
        var above=AccessTools.Method(view.GetType(),"FloorAboveViewed");
        foreach(string field in new[]{"_viewed","_furnished","_held"})
        {
            var list=(List<InteriorVolume>)AccessTools.Field(view.GetType(),field).GetValue(view)!;
            list.Add(room);
            foreach(bool cut in new[]{false,true,true,false,true,false})
            {
                floors.Clear();
                floors["ground"]=1;
                floors[id]=field=="_held" ? 2 : 0;
                setHidden.Invoke(view,[Deck.ModId,new[]{cut ? Deck.Id : Hold.Id}]);
                show.Invoke(view,null);
                if (!ReferenceEquals(viewedAt.Invoke(view,[occupant]),room)) throw new Exception("missing occupied "+field);
                above.Invoke(view,[occupant,null]);
                if (!floors.ContainsKey(id) || floors["ground"]!=1 || cut && field=="_held" && floors[id]!=2)
                    throw new Exception("lost native floor "+field);
            }
            list.Remove(room);
        }
        floors.Clear();
        show.Invoke(view,null);
        if (floors.GetValueOrDefault(id,-1)!=0) throw new Exception("missing deck interior on return");
        Console.WriteLine("PASS native FloorAboveViewed with occupied, furnished and held rooms during repeated cutaways");
        StepFloors(view,snapshot,ship);
        // Native lamps use the same matrix as the building, including a
        // separate local installation rotation and the interpolated pose.
        var lamps=(List<WorldLight>)AccessTools.Field(owner.GetType(),"_lamps").GetValue(owner)!;
        Vector3 LampAt(Matrix4x4 pose,bool cut)
        {
            lamps.Clear();
            ShipLighting.HideDeckLamps=cut;
            try { meshes.DrawBuilding("sample-lamp","5418-lights_otto.mod",pose,null,Deck.Id,"light"); }
            finally { ShipLighting.HideDeckLamps=false; }
            if (cut && lamps.Count!=0) throw new Exception("upper lamp leaked into hold");
            return cut ? default : lamps.First().Position;
        }
        var bulb=LampAt(Matrix4x4.Identity,false);
        var offset=Matrix4x4.CreateRotationY(.8f)*Matrix4x4.CreateTranslation(370,110,-340);
        foreach(var yaw in new[]{0f,-.78f,1.62f})
        {
            var pose=offset*Matrix4x4.CreateRotationY(yaw)*Matrix4x4.CreateTranslation(45137,1125+100*yaw,-17968);
            if (Vector3.Distance(LampAt(pose,false),Vector3.Transform(bulb,pose))>.01f)
                throw new Exception("moving fixture and light separated");
            LampAt(pose,true);
        }
        Console.WriteLine("PASS native building lamp follows ship yaw, altitude and local offset, off in hold");
        foreach(var angles in new float[]?[]{null,[.34f,1.2f]})
        {
            lamps.Clear();
            var mount=Matrix4x4.CreateRotationY(1.5f)*Matrix4x4.CreateTranslation(ship.Position);
            foreach(var record in new[]{BallTurret.Id,BallTurret.Wing})
            {
                var cradle=BarrelDrive.Cradle(record,mount,angles);
                var rotor=BarrelDrive.Rotor(record,mount,angles,1.1f);
                if (!meshes.DrawBuilding("rotor/"+record,Rig.Fittings["BallRotor"],rotor,null,Deck.Id) ||
                    rotor.Translation!=cradle.Translation ||
                    Vector3.Distance(Vector3.TransformNormal(Vector3.UnitZ,rotor),Vector3.TransformNormal(Vector3.UnitZ,cradle))>.0001f ||
                    Vector3.Distance(Vector3.TransformNormal(Vector3.UnitY,rotor),Vector3.TransformNormal(Vector3.UnitY,cradle))<.9f)
                    throw new Exception("invalid barrel transform or missing mesh "+record);
            }
            Rig.GunLights(meshes,lamps,"fixture",BallTurret.Wing,mount,angles);
            if (lamps.Count!=3 || lamps.Any(l=>!WorldLights.IsLit(l,1,true) || !cache.Contains(l.PlacementId)) ||
                lamps.Count(l=>l.Type==WorldLightType.Point)!=2 ||
                Vector3.Distance(lamps[0].Position,lamps[1].Position)<25)
                throw new Exception("gun lights missing or not attached "+string.Join(",",lamps.Select(l=>l.PlacementId)));
        }
        Console.WriteLine("PASS fixed and turning powered gun glass, forward spot and warm light on each housing");
        var grates=new int[Deck.Rows];
        var movingDeck=new Deck(ship.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,1.15f));
        lamps.Clear();
        Rig.WindowLamps(meshes,lamps,movingDeck,grates,Vector3.Zero);
        if (lamps.Count!=0) throw new Exception("lights on closed deck");
        grates[0]=1;
        grates[^1]=1<<(Deck.Columns-1);
        Rig.WindowLamps(meshes,lamps,movingDeck,grates,Vector3.Zero);
        if (lamps.Count!=2 || lamps.Any(l=>!cache.Contains(l.PlacementId) || !WorldLights.IsLit(l,1,true) ||
            l.Type!=WorldLightType.Spot || movingDeck.ToLocal(l.Position).Y>=16) ||
            Vector3.Distance(movingDeck.ToLocal(lamps[0].Position),Deck.Windows[0].Position+new Vector3(0,-5.5f,29))>.1f)
            throw new Exception("grate lamp placement on rotated ship");
        Array.Fill(grates,(1<<Deck.Columns)-1);
        lamps.Clear();
        Rig.WindowLamps(meshes,lamps,movingDeck,grates,Deck.Windows[^1].Position);
        if (lamps.Count!=Rig.WindowBudget || lamps.Select(l=>l.PlacementId).Distinct().Count()!=Rig.WindowBudget ||
            !lamps[0].PlacementId.EndsWith("/"+(Deck.Windows.Length-1)))
            throw new Exception("grate lamp budget or focus");
        lamps.Clear();
        Console.WriteLine("PASS lights attached under open grates, closed deck dark, bounded nearest lamps across 195 openings");
        var rig=new Rig(".");
        void Draw(bool cut,Access links)
        {
            cache.Clear();
            rig.DrawHold(meshes,new Deck(ship.Position,Quaternion.Identity),ship with {Links=links},
                snapshot,cut,Vector3.UnitY*500,Vector3.Zero);
        }
        bool Has(string name)=>cache.Contains(Deck.ModId+"/hold/"+name);
        Draw(true,Access.None);
        if (Has("liner") || Has("services") || Has("bow") || !Has("landing/1") || Has("aftSpan/1") || Has("span/-1") || Has("side/1") ||
            !Has("floor") || !Has("room") || !Has("rails") || !Has("sideStop/-1"))
            throw new Exception("hold isolation "+string.Join(",",cache.Keys.Cast<object>().Take(6)));
        cache.Clear();
        rig.DrawHold(meshes,new Deck(ship.Position,Quaternion.Identity),ship with {Links=Access.None},
            snapshot,true,new(0,500,400),Vector3.Zero);
        if (Has("wall/1/375") || !Has("sill/1/375") || !Has("wall/1/-85"))
            throw new Exception("cached baffle occlusion");
        Draw(true,Access.None);
        if (!Has("wall/1/375")) throw new Exception("baffle failed to return");
        Console.WriteLine("PASS camera-dependent baffles on reused hold layout");
        Draw(true,Access.PortLadder|Access.StarboardDoor);
        if (!Has("aftSpan/1") || Has("aftSpan/-1") || !Has("span/-1") || !Has("access/-1") || Has("span/1")) throw new Exception("side ladder cut");
        Draw(false,Access.None);
        if (!Has("liner") || !Has("services") || !Has("span/1") || !Has("span/-1"))
            throw new Exception("missing skylight scenery");
        Console.WriteLine("PASS hold scenery, side ladder access and deck skylight details");
        var landing=ship with {Parked=false,Landing=true,Rooms=[]};
        floors[id]=int.MaxValue;
        CabinDrawing.Show(landing,0,floors);
        if (floors[id]!=0) throw new Exception("stale landing floor");
        Console.WriteLine("PASS native interior visibility before path bake, one cached house through floor 0/1/0 and landing");
    }
}
