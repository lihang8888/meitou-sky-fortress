// SPDX-License-Identifier: GPL-3.0-or-later
using SkyFortressLab;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using System.Buffers.Binary;
using System.Text;

static class Assets
{
    const string Old="FloatingBaseMovementLab.mod";
    static string Key(string id) => id.Replace(Old,"SkyFortressLab.mod",StringComparison.Ordinal);

    public static void Prepare(string source,string folder)
    {
        var f=FcsReader.ReadFile(Path.Combine(source,Old));
        f.Description="Sky Fortress - Meitou mobile base";
        foreach(var r in f.Records)
        {
            r.StringId=Key(r.StringId);
            if (r.StringId=="100005-SkyFortressLab.mod")
            {
                r.References.Remove("interior");
                r.Bools["creates player town"]=false;
            }
            foreach(var refs in r.References.Values)
            {
                // Keep the original definition loadable for already-built winches only.
                refs.RemoveAll(x=>Key(x.TargetStringId)=="100007-SkyFortressLab.mod");
                for(int i=0;i<refs.Count;i++) refs[i]=refs[i] with {TargetStringId=Key(refs[i].TargetStringId)};
            }
        }
        // Meitou only resolves the stock atlas for a BUILDING_PART, not a
        // loose mesh whose sole submesh is named "StaticObject". These are
        // draw-only records, never placed sites or research unlocks.
        void Rotor(int id,string name)
        {
            var building=new FcsRecord { Type=f.Records.Single(x=>x.StringId=="100005-SkyFortressLab.mod").Type,
                Name=name, StringId=$"{id}-SkyFortressLab.mod",Flags=16 };
            var part=new FcsRecord { Type=f.Records.Single(x=>x.StringId=="100006-SkyFortressLab.mod").Type,
                Name=name+"_part", StringId=$"{id+1}-SkyFortressLab.mod",Flags=16 };
            part.Filenames["phs or mesh"]=@".\data\buildings\windmill\"+name+".mesh";
            part.References["material"]=[new("1997-gamedata.base",0,0,0)];
            building.Floats["scale"]=1;
            building.References["parts"]=[new(part.StringId,0,100,0)];
            f.Records.Add(building);
            f.Records.Add(part);
        }
        Rotor(100101,"windmill03_head");
        Rotor(100103,"windmill03_blades_5");
        // Ship equipment is already enabled on both start lists. Put the
        // remote station on those same lists without a research dependency.
        foreach(var r in f.Records)
            if (r.References.TryGetValue("enable buildings",out var enabled) &&
                enabled.Any(x=>x.TargetStringId==ShipTown.Engine))
            {
                enabled.Add(new(ShipTown.Tap,0,0,0));
                enabled.Add(new(ShipTown.OilInlet,0,0,0));
                enabled.Add(new(Hold.Ladder,0,0,0));
                enabled.Add(new(Hold.Door,0,0,0));
                foreach(var k in HighDeck.Catalog) enabled.Add(new(k.Id,0,0,0));
                enabled.Add(new(Deck.Stair,0,0,0));
                enabled.Add(new(Deck.Grate,0,0,0));
                enabled.Add(new(BallTurret.Id,0,0,0));
                enabled.Add(new(BallTurret.Wing,0,0,0));
            }
        const string desk="100111-SkyFortressLab.mod", gun="100114-SkyFortressLab.mod";
        FcsRecord Add(string id,FcsRecordType type,string title)
        {
            var b=new FcsRecord {Type=(int)type,Name=title,StringId=id,Flags=16};
            f.Records.Add(b);
            return b;
        }
        const string skin="100119-SkyFortressLab.mod";
        var atlas=Add(skin,FcsRecordType.MaterialSpec,"Sky Foundry");
        atlas.Filenames["texture map"]=@".\data\buildings\SkyFortress\FBSkyFoundry_DIF.dds";
        atlas.Filenames["normal map"]=@".\data\buildings\SkyFortress\FBSkyFoundry_NML.dds";
        atlas.Ints["tile X"]=atlas.Ints["tile Y"]=1;
        atlas.Floats["specular mult"]=.65f;
        // A passive output slot uses the game's own inventory, UI and save
        // data. Only the ship's water distributor can put water in it.
        var faucet=Add(ShipTown.Tap,FcsRecordType.Building,"舰载供水终端");
        faucet.Strings["Description"]="接入舰载水箱。耗电 5，自动向 15 米内需要水的设备供水。可装在甲板、室内和楼上。停电时仍可手动取用余水。";
        faucet.Bools["is exterior furniture"]=faucet.Bools["is interior furniture"]=true;
        faucet.Bools["creates player town"]=false;
        faucet.Ints["power output"]=-5;
        faucet.Ints["build materials"]=3;
        faucet.Ints["max operators"]=0;
        faucet.Floats["building height"]=17;
        faucet.Floats["scale"]=faucet.Floats["build speed mult"]=1;
        faucet.Floats["max slope"]=20;
        faucet.Floats["vertical position tolerance"]=5;
        faucet.References["construction"]=[new("42159-gamedata.base",2,0,0),new("42164-gamedata.base",1,0,0)];
        var pipe=Module("100221-SkyFortressLab.mod","ServiceTap");
        pipe.Bools["affects footprint"]=true;
        pipe.Floats["footprint vertical"]=1;
        pipe.Filenames["xml collision"]=@".\data\buildings\SkyFortress\ServiceTap_COL.xml";
        faucet.References["parts"]=[new(pipe.StringId,0,100,0)];
        var buffer=Add("100222-SkyFortressLab.mod",FcsRecordType.BuildingFunctionality,"Water outlet");
        buffer.Ints["function"]=26;
        buffer.Ints["max operators"]=0;
        buffer.Floats["production mult"]=0;
        buffer.Floats["use range"]=20;
        buffer.Bools["output per day"]=true;
        buffer.References["produces"]=[new(ShipTown.WaterItem,ShipTown.TankSize,0,0)];
        faucet.References["functionality"]=[new(buffer.StringId,0,100,0)];

        var inlet=Add(ShipTown.OilInlet,FcsRecordType.Building,"舰载输油终端");
        foreach(var p in faucet.Bools) inlet.Bools[p.Key]=p.Value;
        foreach(var p in faucet.Ints) inlet.Ints[p.Key]=p.Value;
        foreach(var p in faucet.Floats) inlet.Floats[p.Key]=p.Value;
        inlet.Strings["Description"]="耗电 5。自动收取 15 米内燃料制作器的成品，暂存 10 份，每 2 秒向下层油库输送 1 份。停电保留库存。";
        inlet.References["construction"]=[..faucet.References["construction"]];
        var oilPump=Module("100283-SkyFortressLab.mod","OilInlet");
        oilPump.Bools["affects footprint"]=true;
        oilPump.Floats["footprint vertical"]=1;
        oilPump.Filenames["xml collision"]=@".\data\buildings\SkyFortress\OilInlet_COL.xml";
        inlet.References["parts"]=[new(oilPump.StringId,0,100,0)];
        var queue=Add("100284-SkyFortressLab.mod",FcsRecordType.BuildingFunctionality,"Fuel inlet");
        foreach(var p in buffer.Ints) queue.Ints[p.Key]=p.Value;
        foreach(var p in buffer.Floats) queue.Floats[p.Key]=p.Value;
        foreach(var p in buffer.Bools) queue.Bools[p.Key]=p.Value;
        queue.References["produces"]=[new(ShipTown.FuelItem,ShipTown.TankSize,0,0)];
        inlet.References["functionality"]=[new(queue.StringId,0,100,0)];
        var steps=Add(Deck.Stair,FcsRecordType.Building,"舰尾连接梯");
        steps.Strings["Description"]="在主甲板尾缘的蓝点选择位置。完工后开放尾部平台通行。拆除最后一座前请撤回尾部人员。";
        steps.Bools["is exterior furniture"]=true;
        steps.Bools["creates player town"]=false;
        steps.Ints["build materials"]=4;
        steps.Floats["building height"]=16;
        steps.Floats["build speed mult"]=steps.Floats["scale"]=1;
        steps.Floats["max slope"]=25;
        steps.Floats["vertical position tolerance"]=5;
        steps.References["construction"]=[new("42159-gamedata.base",4,0,0)];
        var landing=Module("100121-SkyFortressLab.mod","SternSteps");
        landing.Bools["affects footprint"]=true;
        landing.Floats["footprint vertical"]=1;
        landing.Filenames["xml collision"]=@".\data\buildings\SkyFortress\SternSteps_COL.xml";
        steps.References["parts"]=[new(landing.StringId,0,100,0)];
        foreach(var k in HighDeck.Catalog.Concat(HighDeck.Legacy))
        {
            var item=Add(k.Id,FcsRecordType.Building,k.Name);
            if (k.Link) item.Strings["building group"]=SpanKit.Label;
            item.Strings["Description"]=k.Link ? "点蓝点固定起点，移动鼠标调整长度和偏移，再点一次放置。右键取消起点。点桥面可整座拆除。" :
                k.Landing ? "3 米见方。接在梯口，可向左、向右或直行，再接楼梯、平台或栈桥。" :
                k.Bare ? (k.Root ? "从主甲板两舷起步。" : k.Rise<0 ? $"下降 {-k.Rise/10} 米，最低到高架第一层。" : $"上升 {k.Rise/10} 米。")+"梯口可接平台、转角台或继续接梯，可连续规划。":
                $"对准梯顶或平台边缘的蓝点。平台宽 {k.Width/10} 米，长 {k.Length/10} 米。"+
                (k.Rise>0 ? $"上升 {k.Rise/10} 米。" : "同层相连后可跨缝摆放家具。");
            foreach(var pair in steps.Bools) item.Bools[pair.Key]=pair.Value;
            foreach(var pair in steps.Floats) item.Floats[pair.Key]=pair.Value;
            int cost=2+k.Width*k.Length/1800+k.Run/30;
            item.Ints["build materials"]=cost;
            item.References["construction"]=[new("42159-gamedata.base",cost,0,0)];
            var panel=Module($"{k.Node+1}-SkyFortressLab.mod",k.Model);
            panel.Bools["affects footprint"]=true;
            panel.Floats["footprint vertical"]=1;
            panel.Filenames["xml collision"]=@".\data\buildings\SkyFortress\HighMount_COL.xml";
            item.References["parts"]=[new(panel.StringId,0,100,0)];
        }
        var grate=Add(Deck.Grate,FcsRecordType.Building,"甲板透视格栅");
        grate.Strings["Description"]="主甲板可连续拼铺，逐块选择蓝点。建成后可透过格栅看到下方，人员照常通行。拆除恢复甲板。";
        grate.Bools["is exterior furniture"]=true;
        grate.Bools["creates player town"]=false;
        grate.Ints["build materials"]=2;
        grate.Floats["building height"]=1;
        grate.Floats["scale"]=grate.Floats["build speed mult"]=1;
        grate.Floats["max slope"]=25;
        grate.Floats["vertical position tolerance"]=5;
        grate.References["construction"]=[new("42159-gamedata.base",2,0,0)];
        var grille=Module("100275-SkyFortressLab.mod","Skylight");
        grille.Bools["affects footprint"]=true;
        grille.Floats["footprint vertical"]=1;
        grille.Filenames["xml collision"]=@".\data\buildings\SkyFortress\Skylight_COL.xml";
        grate.References["parts"]=[new(grille.StringId,0,100,0)];
        foreach(var (id,title,model,tip) in new[]{
            (Hold.Ladder,"舷侧检修梯","ServiceHead","在主甲板两舷中部选蓝点，完工后开通直达机舱的外梯。"),
            (Hold.Door,"尾舱通道","SternHatch","按 Shift+G 进入机舱视图，在尾部左右任选通道接入下沉平台。")})
        {
            var b=Add(id,FcsRecordType.Building,title);
            b.Strings["Description"]=tip;
            foreach(var pair in steps.Ints) b.Ints[pair.Key]=pair.Value;
            foreach(var pair in steps.Floats) b.Floats[pair.Key]=pair.Value;
            foreach(var pair in steps.Bools) b.Bools[pair.Key]=pair.Value;
            b.References["construction"]=[..steps.References["construction"]];
            var module=Module((Hold.Node(id)!.Value+1)+"-SkyFortressLab.mod",model);
            module.Bools["affects footprint"]=true;
            module.Floats["footprint vertical"]=1;
            module.Filenames["xml collision"]=@".\data\buildings\SkyFortress\"+model+"_COL.xml";
            b.References["parts"]=[new(module.StringId,0,100,0)];
        }
        foreach(var (id,model,tip) in new[]{
            (ShipTown.Engine,"Turbine","左右舷各两台。点轮机管理全船电源和油路，可在环廊仪表台或机旁直接加油。"),
            (ShipTown.Battery,"Cells","前段主电容，储存船上电网的剩余电力。"),
            (ShipTown.Pump,"Cistern","系泊放下抽水管，飞行中也自动收集非酸性雨水。两站水量合计显示在右舷水池。可到对应水站取水。")})
        {
            var b=f.Records.Single(r=>r.StringId==id);
            b.Strings["Description"]="按 Shift+G 切到机舱，在蓝色机座安装。"+tip;
            if (id==ShipTown.Engine)
            {
                // The inherited 500-unit recipe also controls native hauling,
                // inventory transfers and Meitou's limit when reading saves.
                var function=b.References["functionality"].Single().TargetStringId;
                var inputs=f.Records.Single(r=>r.StringId==function).References["consumes"];
                if (inputs.Single().TargetStringId!=ShipTown.FuelItem) throw new InvalidDataException("Unexpected turbine recipe");
                inputs[0]=inputs[0] with {Value0=ShipTown.Buffer};
                b.Strings["Description"]+=$"每台最多储备 {ShipTown.Buffer} 份燃料。";
            }
            var part=f.Records.Single(r=>r.StringId==b.References["parts"][0].TargetStringId);
            part.Filenames["phs or mesh"]=@".\data\buildings\SkyFortress\"+model+".mesh";
            part.Filenames["xml collision"]=@".\data\buildings\SkyFortress\"+model+"_COL.xml";
            part.References["material"]=[new(skin,0,100,0)];
            part.Bools["affects footprint"]=true;
            part.Floats["footprint vertical"]=1;
        }
        foreach(var (name,id) in Rig.Fittings)
        {
            var fixture=Add(id,FcsRecordType.Building,name);
            var piece=Module((int.Parse(id.Split('-')[0])+1)+"-SkyFortressLab.mod",name);
            if (name is "HoldFloor" or "HullLiner") piece.References["material"]=[new("716-gamedata.base",0,100,0)];
            fixture.Floats["scale"]=1;
            fixture.References["parts"]=[new(piece.StringId,0,100,0)];
        }
        void Station(string id,string title,string tip,string hinge,float drop)
        {
            var station=Add(id,FcsRecordType.Building,title);
            station.Strings["Description"]=tip+" 右键操作台派驻炮手。六发鱼叉，基础射程 120 米，耗电 13。";
            station.Bools["is exterior furniture"]=true;
            station.Bools["is interior furniture"]=true;
            station.Bools["creates player town"]=false;
            station.Ints["power output"]=-13;
            station.Ints["build materials"]=18;
            station.Ints["max operators"]=-1;
            station.Ints["select sound"]=41;
            station.Floats["building height"]=16;
            station.Floats["scale"]=station.Floats["build speed mult"]=1;
            station.Floats["max slope"]=25;
            station.Floats["vertical position tolerance"]=5;
            station.Floats["hardness"]=30;
            station.Floats["output rate"]=90;
            station.References["construction"]=[new("579-gamedata.base",6,0,0),new("42160-gamedata.base",6,0,0),
                new("42164-gamedata.base",6,0,0)];
            station.References["functionality"]=[new("2837-gamedata.base",0,100,0)];
            station.References["gun turret"]=[new(gun,0,100,0)];
            station.References["parts"]=[new(desk,0,100,0),new(hinge,0,100,0)];
            if (id==BallTurret.Id)
            {
                var sleeve=Module("100118-SkyFortressLab.mod","BallKeel");
                station.References["parts"].Add(new(sleeve.StringId,0,100,0));
            }
            var ring=Module(hinge,"BallYoke");
            ring.Ints["rotation function"]=5;
            ring.Ints["rotation axis"]=1;
            ring.Floats["offset Y"]=-drop;
            ring.References["parts"]=[new(BallTurret.Globe,0,100,0)];
        }
        Station(BallTurret.Id,"球形自动鱼叉炮（主甲板）","在露天主甲板自由放置，炮舱悬挂在船腹。",BallTurret.Ring,BallTurret.Drop);
        Station(BallTurret.Wing,"球形自动鱼叉炮（翼台）","吸附至前后四块下层突出平台的蓝色挂点。",BallTurret.WingRing,BallTurret.Depth(BallTurret.Wing));
        FcsRecord Module(string id,string model)
        {
            var part=Add(id,FcsRecordType.BuildingPart,model);
            part.Filenames["phs or mesh"]=@".\data\buildings\SkyFortress\"+model+".mesh";
            part.References["material"]=[new(skin,0,100,0)];
            return part;
        }
        var control=Module(desk,"BallConsole");
        control.Bools["affects footprint"]=true;
        control.Floats["footprint vertical"]=1;
        control.Filenames["xml collision"]=@".\data\buildings\SkyFortress\BallConsole_COL.xml";
        var globe=Module(BallTurret.Globe,"BallShell");
        globe.Ints["rotation function"]=5;
        globe.Ints["rotation axis"]=0;
        var weapon=Add(gun,FcsRecordType.GunData,"六连装自动鱼叉");
        weapon.Ints["accuracy perfect skill"]=70;
        weapon.Ints["num shots"]=6;
        weapon.Ints["range"]=1200;
        weapon.Ints["shoot sound"]=3;
        weapon.Floats["accuracy deviation at 0 skill"]=1;
        weapon.Floats["aim speed"]=1;
        weapon.Floats["barrel pos Y"]=0;
        weapon.Floats["barrel pos Z"]=BallTurret.Barrel;
        weapon.Floats["radius"]=1;
        weapon.Floats["reload time max"]=4;
        weapon.Floats["reload time min"]=2;
        weapon.Floats["shot speed"]=1000;
        weapon.Filenames["live ammo"]=@".\data\buildings\tower\harpoonLive01.mesh";
        // MaterialResolver looks up plain meshes by filename. Give each
        // cut deck strip the intact floor's FCS binding without adding parts
        // to the buildable hull, its footprint or the construction menu.
        var floorPart=f.Records.Single(r=>r.StringId=="100006-SkyFortressLab.mod");
        const int firstStrip=100294;
        for(int n=1;n<=Deck.Columns;n++)
            Module($"{firstStrip+n-1}-SkyFortressLab.mod","SkyRow"+n).References["material"]=[..floorPart.References["material"]];
        // Categories are native FCS data. Preserve record IDs and the two
        // start lists, including the exclusion of retired camp pieces.
        foreach(var r in f.Records.Where(r=>r.Type==(int)FcsRecordType.Building))
        {
            string? section=r.StringId switch
            {
                ShipTown.Hull or ShipTown.Winch or Deck.Stair or Hold.Ladder or Hold.Door=>"舰体",
                ShipTown.Engine or ShipTown.Battery or ShipTown.Pump=>"机舱",
                ShipTown.Tap or ShipTown.OilInlet or Deck.Grate=>"甲板",
                BallTurret.Id or BallTurret.Wing=>"防御",
                _ when HighDeck.TypeOf(r.StringId)!=null=>"高架",
                _=>null
            };
            if (section!=null) r.Strings["building category"]="浮空堡垒·"+section;
        }
        f.NextId=Math.Max(f.NextId,SpanKit.Next);
        FcsWriter.WriteFile(f,Path.Combine(folder,"SkyFortressLab.mod"));
        var src=Path.Combine(source,"buildings","SkyFortress");
        var dst=Path.Combine(folder,"buildings","SkyFortress");
        Directory.CreateDirectory(dst);
        foreach(var file in Directory.EnumerateFiles(src))
        {
            string name=Path.GetFileNameWithoutExtension(file).Replace("FBSky","");
            string path=Path.Combine(dst,Path.GetFileName(file));
            // Meitou generates this gallery without the old permanent stair meshes and collision.
            if (File.Exists(path)) continue;
            if (name is "LowerGallery" or "LowerAccent" or "LowerCopper" or "LowerGallery_COL") continue;
            if (!path.EndsWith(".mesh"))
            {
                if (Path.GetExtension(path) is ".dds" or ".xml") File.Copy(file,path);
                continue;
            }
            var mat=name switch {
                "SkyFortress"=>"SkyFortressRustHull",
                "Envelope"=>"FBSkyCanvas", "KeelIron"=>"SkyFortressRustIron",
                "Oxide" or "LowerAccent" or "BatteryDetail" or "PowerDetail" or "WaterDetail" or "Ram"=>"FBSkyPaint",
                "Scute" or "WaterPlate"=>"FBSkyTankPlate",
                "Sheet" or "LowerCopper" or "CoreRotor" or "BatteryCopper" or "WaterCopper" or "PowerCopper"=>"FBSkyCopperMach",
                "Patch"=>"FBSkyHide", "PowerPit" or "BatteryPit"=>"FBSkyPitDark",
                "BatteryGlow"=>"FBSkyBlueGlow", "WaypointArrow" or "WaypointRing"=>"FBSkyBeacon",
                _=>"FBSkyGrateIron"
            };
            // The project's Ogre 1.8 generator emits a single submesh with a
            // placeholder. Preserve multi-material meshes and every vertex.
            var data=File.ReadAllBytes(file);
            var marker="StaticObject\n"u8;
            if (data.AsSpan(37).StartsWith(marker))
            {
                if (BitConverter.ToUInt16(data,24)!=0x3000 || BitConverter.ToUInt16(data,31)!=0x4000)
                    throw new InvalidDataException(file);
                var replacement=Encoding.ASCII.GetBytes(mat+"\n");
                int delta=replacement.Length-marker.Length;
                foreach (int offset in new[]{26,33})
                    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),BitConverter.ToInt32(data,offset)+delta);
                data=[..data[..37],..replacement,..data[(37+marker.Length)..]];
            }
            File.WriteAllBytes(path,data);
        }
        string material=File.ReadAllText(Path.Combine(src,"SkyFortressHull.material"));
        string template=material[material.IndexOf("material SkyFortressRustHull",StringComparison.Ordinal)..];
        template=template[..template.IndexOf("\nmaterial SkyFortressRustIron",StringComparison.Ordinal)];
        foreach(var (name,colour,normal) in new[]{
            ("FBSkyFoundry","FBSkyFoundry_DIF.dds","FBSkyFoundry_NML.dds"),
            ("FBSkyCanvas","FBSkyCanvas.dds","Tiling_Cloth_normal.dds"),
            ("FBSkyPaint","redpaintrust.dds","redpaintrust_n.dds"),
            ("FBSkyHide","Leatheresque_DIF.dds","Leatheresque_NML.dds"),
            ("FBSkyBlueGlow","FBSkyBlueGlow.dds","FBSkyEmissiveFlat_n.dds"),
            ("FBSkySteam","FBSkySteamPuff.dds","FBSkyEmissiveFlat_n.dds"),
            ("FBSkyBeacon","FBSkyBlueGlow.dds","FBSkyEmissiveFlat_n.dds")})
            material+="\n"+template.Replace("SkyFortressRustHull",name).Replace("Barge01_DIF.dds",colour).Replace("Barge01_NML.dds",normal);
        File.WriteAllText(Path.Combine(dst,"SkyFortressHull.material"),material);
    }
}
