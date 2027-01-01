// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Data;
using Meitou.Content;
using Meitou.Data.Ogre;
using Meitou.Data.Gameplay.Construction;
using Meitou.Modding;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Player;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Production;
using SkyFortressLab;

static class PackageChecks
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    public static void Run(string gameDir,string folder)
    {
        var order = new LoadOrder();
        foreach (string name in LoadOrder.BaseFiles)
            order.Entries.Add(new(name, Path.Combine(gameDir,"data",name)));
        order.Entries.Add(new("SkyFortressLab.mod",Path.Combine(folder,"SkyFortressLab.mod")));
        var db = GameDatabase.Load(order);
        var lists=Meitou.Data.Fcs.FcsReader.ReadFile(Path.Combine(folder,"SkyFortressLab.mod")).Records
            .Where(r=>r.References.ContainsKey("enable buildings"))
            .Select(r=>r.References["enable buildings"].Select(x=>x.TargetStringId)
                .Where(id=>id.EndsWith("-SkyFortressLab.mod",StringComparison.Ordinal)).ToHashSet())
            .Where(s=>s.Contains(ShipTown.Hull)).ToArray();
        Check(lists.Length==2 && lists[0].SetEquals(lists[1]),"ship start lists");
        var unlocked=lists[0];
        var menu=new Meitou.Game.Building.BuildMenu(unlocked.Select(id=>BuildingBuildData.From(db.Find(id)!,db)).ToArray());
        var categories=menu.Categories(unlocked);
        Check(categories.Count==5 && unlocked.Count==25+SpanKit.All.Length && !unlocked.Contains(ShipTown.Winch) &&
            !HighDeck.Legacy.Any(k=>unlocked.Contains(k.Id)),"unexpected ship catalog");
        foreach(var (name,count) in new[]{("舰体",4),("甲板",3),("机舱",3),("高架",13+SpanKit.All.Length),("防御",2)})
        {
            string label="浮空堡垒·"+name;
            Check(categories.Contains(label) && menu.Groups(label,unlocked).Sum(g=>g.Members.Count)==count,label);
        }
        var high=menu.Groups("浮空堡垒·高架",unlocked);
        Check(high.Count==14 && high.Single(g=>g.Members.Count==SpanKit.All.Length).Members.All(m=>HighDeck.TypeOf(m.Id)?.Link==true),
            "extension spans must share a single group");
        Console.WriteLine("PASS native ship build menu, five categories, one bridge group with all spans on both starts");
        var resources=OgreScriptResources.ForInstall(GameInstall.Open(gameDir),order);
        resources.AddModFolder(folder);
        var library=OgreMaterialLibrary.Load(resources);
        foreach(string name in new[]{"active","alt","caret","compass","glass","needle","plate","rail","speed","stop","switch"})
        {
            var png=File.ReadAllBytes(Path.Combine(folder,"Instruments",name+".png"));
            Check(png.Length>=33 && png.AsSpan(1,3).SequenceEqual("PNG"u8) && png.AsSpan(12,4).SequenceEqual("IHDR"u8),name);
        }
        Console.WriteLine("PASS cockpit texture package");
        var art=Path.Combine(folder,"buildings","SkyFortress");
        // Plain moving meshes use the first material candidate. FCS part
        // bindings take precedence over the identically named Ogre script.
        var resolver=new Meitou.Game.Rendering.Objects.MaterialResolver(db,library,new AssetLocator(GameInstall.Open(gameDir)));
        Meitou.Game.Rendering.Objects.SurfaceMaterial DeckSkin(string name)
        {
            var path=Path.Combine(art,name+".mesh");
            using var mesh=OgreMeshReader.ReadFile(path);
            return resolver.Candidates(path,mesh.SubMeshes.Single()).First();
        }
        var intact=DeckSkin("SkyFortress");
        for(int n=1;n<=Deck.Columns;n++)
        {
            var strip=DeckSkin("SkyRow"+n);
            Check(!string.IsNullOrEmpty(intact.Diffuse) && strip with {Description=intact.Description} == intact,
                $"SkyRow{n} {strip.Diffuse} / {strip.Normal} differs from deck {intact.Diffuse} / {intact.Normal}");
        }
        Console.WriteLine($"PASS native deck and all strip material bindings {intact.Diffuse} / {intact.Normal}");
        var textures=new HashSet<string>();
        foreach(var file in Directory.GetFiles(art,"*.mesh"))
        {
            using var mesh=OgreMeshReader.ReadFile(file);
            foreach(var part in mesh.SubMeshes)
            {
                var mat=library.Find(part.MaterialName) ?? throw new Exception("Missing material "+part.MaterialName);
                foreach(var unit in mat.Techniques.SelectMany(x=>x.Passes).SelectMany(x=>x.TextureUnits))
                    if (unit.Name is "diffuseMap" or "normalMap" && !string.IsNullOrEmpty(unit.Texture))
                        textures.Add(unit.Texture);
            }
        }
        Check(textures.Contains("FBSkyCanvas.dds") && textures.Contains("Leatheresque_DIF.dds") &&
            textures.Contains("redpaintrust.dds") && textures.Contains("FBSkyBlueGlow.dds"),"missing hull textures");
        foreach(var (key,name) in new[]{(Rig.Blades,"windmill03_blades_5"),(Rig.Hub,"windmill03_head")})
        {
            var part=db.Find(db.Find(key)!.GetReferences("parts").Single().TargetStringId)!;
            Check(part.Filenames["phs or mesh"].EndsWith(name+".mesh") &&
                part.GetReferences("material").Single().TargetStringId=="1997-gamedata.base","rotor material");
            using var mesh=OgreMeshReader.ReadFile(Path.Combine(gameDir,"data","buildings","windmill",name+".mesh"));
            Check(mesh.SubMeshes.Count>0,"missing rotor");
            if (key==Rig.Blades)
            {
                float radius=mesh.SubMeshes.SelectMany(sub=>(sub.VertexData??mesh.SharedVertexData)!.ReadPositions()!)
                    .Max(p=>new Vector2(p.X,p.Y).Length())*1.12f;
                Check(radius<127,"rotor clearance assumes a radius below 127");
            }
        }
        var atlas=db.Find("1997-gamedata.base")!;
        foreach(string field in new[]{"texture map","normal map"})
        {
            var path=Path.Combine(gameDir,atlas.Filenames[field]);
            Check(File.Exists(path) && new FileInfo(path).Length>128,"missing windmill "+field);
        }
        Console.WriteLine("PASS rotor hub and five-blade rotor, native windmill diffuse and normal maps");
        foreach(var texture in textures) Check(resources.Contains(texture),"Missing texture "+texture);
        Console.WriteLine("PASS material library "+string.Join(", ",textures));
        foreach(var key in new[]{100005,100007,100009,100012,100014,100220})
        {
            var record=db.Find(key+"-SkyFortressLab.mod") ?? throw new Exception("Unknown facility "+key);
            var build=BuildingBuildData.From(record,db);
            var m=MachineData.From(db,record);
            Console.WriteLine($"facility {key} {record.Name} mat={build.BuildMaterials} category={build.Category} output={m?.Output} power={m?.PowerOutput} battery={m?.PowerCapacity} inputs={m?.Inputs.Count}");
        }
        using (var map=Meitou.Data.World.TerrainHeightmap.OpenUnrepaired(Path.Combine(gameDir,"data","newland","land","fullmap.tif")))
        {
            foreach(var (x,z,yaw) in new[]{(28761.225f,-9468.1045f,0f),(27733.994f,-7587.202f,-34.4f),
                (28484.203f,-9270.88f,.4491989f*180/MathF.PI)})
            {
                var ground=new OpenGroundWalkability((a,b)=>map.HeightAt(a,b));
                var flight=new Flight(Console.WriteLine);
                using var path=new PathService(ground,true);
                using var movement=new MovementSystem(path);
                using var w=new World(new WorldSettings {Threads=1},ground,[movement,flight]);
                w.Player.Faction=1;
                var site=new BuildSite {Id="terrain-test",Owner=1,Record=ShipTown.Hull,Complete=true,Materials=[],
                    Position=new(x,map.HeightAt(x,z),z),Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw*MathF.PI/180)};
                w.Buildings.Add(site);
                w.RunTick();
                void Send(ActionKind action,int count)
                {
                    w.Commands.Enqueue(new PilotCommand(action,CharacterId.None){Tick=w.Tick});
                    for(int i=0;i<count;i++) w.RunTick();
                }
                var parked=site.Position;
                Send(ActionKind.Takeoff,180);
                Check(site.Position.Y>parked.Y+30 && w.Snapshot.Buildings.Single() is {Stowed:true,Carrier:not null},
                    "takeoff retained unclaimed hull");
                Send(ActionKind.Land,450);
                Send(ActionKind.Ramp,150);
                var s=w.Snapshot.Extra<ShipView>()!;
                Check(s.Parked && s.Extension==1 && Math.Abs(s.Foot.Y-map.HeightAt(s.Foot.X,s.Foot.Z))<.1f,"terrain ramp");
                var deck=new Deck(s.Position,site.Rotation);
                var meshes=new Rig(".").Animate(deck,s,.1f);
                Check(Vector3.Distance(meshes.Last(m=>m.Mesh.EndsWith("Shoe.mesh")).Transform.Translation,s.Foot)<.02f,
                    "long stair gap");
                if (yaw>0)
                {
                    // The 0.7.1 six-person session, click the main deck while
                    // still standing under the carrier. Use a nonvertical ray.
                    CharacterId[] people=Enumerable.Range(0,6).Select(i=>{
                        float px=x-50+i*20;
                        return w.Characters.Spawn(new CharacterHot {Position=new(px,map.HeightAt(px,z),z),WalkSpeed=30,MaxSpeed=60,Health=100},
                            new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
                    }).ToArray();
                    w.RunTick();
                    var target=new Vector3(99,16,366);
                    var dir=Vector3.Normalize(new Vector3(.25f,-1,.17f));
                    void SelectDeck()
                    {
                        var hit=deck.ToWorld(target);
                        Check(Preview.Press(new UiPickContext(default,hit-dir*400,dir,UiPickPurpose.Target,people,
                            false,w.Snapshot,_=>false,w.Tick,c=>w.Commands.Enqueue(c))),"rotated deck click");
                    }
                    SelectDeck();
                    for(int i=0;i<100;i++) w.RunTick();
                    Check(w.Snapshot.Extra<ShipView>()!.Crew==0,"teleport onto ladder");
                    Send(ActionKind.Ramp,120);
                    Check(people.All(p=>w.Characters.Cold(p.Slot)!.OrderQueue.Front==null),"fold left approach active");
                    Send(ActionKind.Ramp,12);
                    SelectDeck();
                    bool mixed=false;
                    for(int i=0;i<3300;i++)
                    {
                        w.RunTick();
                        var view=w.Snapshot.Extra<ShipView>()!;
                        if (!mixed && view.Crew is >0 and <6)
                        {
                            mixed=true;
                            target=new(125,16,321);
                            SelectDeck();
                        }
                    }
                    var actual=people.Select(id=>deck.ToLocal(w.Characters.Previous[id.Slot].Position)).ToArray();
                    Check(mixed && w.Snapshot.Extra<ShipView>()!.Crew==6 &&
                        Vector3.Distance(actual[0],target)<.1f && actual.All(p=>Vector3.Distance(p,target)<21) &&
                        actual.Distinct().Count()==6,"six crew "+string.Join(", ",actual));
                    Console.WriteLine("PASS six mixed riders, deck ray, folding cancels, native ground path and bow ascent");
                    continue;
                }
                var walker=w.Characters.Spawn(new CharacterHot {Position=s.Foot,WalkSpeed=30,MaxSpeed=60,Health=100},
                    new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
                w.Commands.Enqueue(new PilotCommand(ActionKind.Board,walker){ Tick=w.Tick });
                w.RunTick();
                Check(w.Characters.Cold(walker.Slot)!.Aboard!=null,"boarding at end of long ramp");
                using var transit=new MemoryStream();
                flight.Write(transit);
                transit.Position=0;
                new Flight().Read(transit);
                Console.WriteLine($"PASS terrain ({x},{z}) parked Y={s.Position.Y:F1}, ladder length={Vector3.Distance(s.Foot,deck.ToWorld(ShipView.Gate))/10:F1}m");
            }
        }
        var access=new HarmonyLib.Harmony("skyfortress.checks.crew");
        CrewAccess.Install(access);
        Flight.InstallGroundGuard(access);
        ShipMotion.Install(access);
        ShipMotion.InstallTags(access);
        DeckSight.Install(access);
        DeckDefence.Install(access);
        CabinDrawing.Install(access);
        DeckGunnery.Install(access);
        Flight.InstallBeds(access);
        DeckArmour.Install(access);
        try
        {
            if (Environment.GetEnvironmentVariable("SKYFORTRESS_SCALE")=="1") ScaleChecks.Run(db,GameInstall.Open(gameDir));
            BedChecks.Run(db,GameInstall.Open(gameDir));
            WaterChecks.Run(db);
            FarmClimateChecks.Run(db,GameInstall.Open(gameDir));
            HoldChecks.Crew(db);
            TownChecks.Run(db,GameInstall.Open(gameDir));
            BaseChecks.Run(db);
            CabinChecks.Run(db,GameInstall.Open(gameDir));
            HighChecks.Run(db,GameInstall.Open(gameDir));
            TraceChecks.Run();
        }
        finally { access.UnpatchAll(access.Id); }
    }
}
