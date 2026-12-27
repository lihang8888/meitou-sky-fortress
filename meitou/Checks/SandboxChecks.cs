// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using BuildSandbox;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;

static class SandboxChecks
{
    public static void Run(string folder,string? gameDir,bool prepare)
    {
        string file=Path.Combine(folder,"BuildSandbox.mod");
        if (prepare) FcsWriter.WriteFile(new FcsFile {FileType=FcsFileType.V16,Version=1,NextId=100000,
            Description="Build Sandbox - free materials and all research. TEST SAVES ONLY."},file);
        var manifest=CodeModManifest.Read(Path.Combine(folder,"meitou.json"));
        if (manifest.Id!="build-sandbox" || !ModApi.Supports(manifest.ApiVersion) ||
            typeof(Sandbox).FullName!=manifest.Entry || ModHeader.TryRead(file)?.FileType!=16 ||
            !File.ReadAllBytes(Path.Combine(folder,manifest.Assemblies.Single())).SequenceEqual(File.ReadAllBytes(typeof(Sandbox).Assembly.Location)))
            throw new Exception("Invalid sandbox package");
        Console.WriteLine("PASS independent BuildSandbox manifest, empty FCS and DLL");
        if (string.IsNullOrWhiteSpace(gameDir)) return;
        var order=new LoadOrder();
        foreach(string name in LoadOrder.BaseFiles) order.Entries.Add(new(name,Path.Combine(gameDir,"data",name)));
        order.Entries.Add(new(Path.GetFileName(file),file));
        var db=GameDatabase.Load(order);
        var constants=GameConstants.FromDatabase(db);
        var cons=new ConstructionSystem(db,constants,BodyOptions.Default,new ItemFactory(db,constants),[],"player");
        var ground=new OpenGroundWalkability((_,_)=>3500);
        Sandbox.Install(new HarmonyLib.Harmony("skyfortress.checks.sandbox"));
        var sandbox=new SandboxRules(db,Console.WriteLine);
        using var w=new World(new WorldSettings {Threads=1},ground,[cons,sandbox]);
        w.Player.Faction=1;
        var p=new Vector3(1000,3500,1000);
        var who=w.Characters.Spawn(new CharacterHot {Position=p,WalkSpeed=30,MaxSpeed=60,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
        w.RunTick();
        if (!w.Player.FreeBuild || w.Research.TechLevel<6 || w.Research.CompleteAll(db)!=0)
            throw new Exception("Sandbox failed to complete research");
        var s=cons.PlaceSites(w,[new("898-gamedata.base",p,Quaternion.Identity,BoundsSize:new(14,20,14))],complete:false).Single()!;
        var helper=w.Characters.Spawn(new CharacterHot {Position=p,WalkSpeed=30,MaxSpeed=60,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
        var house=cons.PlaceSites(w,[new("4078-D-TwoStorey.mod",p+Vector3.UnitX*1200,Quaternion.Identity)],complete:false).Single()!;
        for(int i=0;i<75;i++) w.RunTick();
        if (s.Progress>0 || house.Progress>0) throw new Exception("Unattended site advanced");
        w.Commands.Enqueue(new BuildOrder([who,helper],s.Id){Tick=w.Tick});
        void Timed(BuildSite site)
        {
            int ticks=0;
            while(!site.Complete && ticks<120) {w.RunTick();ticks++;}
            if (!site.Complete || Math.Abs(ticks*w.TickSeconds-2)>.04f)
                throw new Exception($"Timing {site.Record}: {ticks} ticks, progress {site.Progress}/{site.Target}");
            Console.WriteLine($"PASS sandbox {site.Record} {ticks} ticks, {ticks*w.TickSeconds:F2}s");
        }
        Timed(s);
        var builder=w.Characters.Spawn(new CharacterHot {Position=house.Position,WalkSpeed=30,MaxSpeed=60,Health=100},
            new CharacterCold {IsPlayer=true,Faction=1},w.Tick);
        w.Commands.Enqueue(new BuildOrder([builder],house.Id){Tick=w.Tick});
        Timed(house);
        if (s.Materials.Length==0 || s.Materials.Any(m=>m.Delivered>0) || !(s.Progress>0))
            throw new Exception($"No material-free progress: {s.Progress}");
        using var normal=new World(new WorldSettings {Threads=1},ground,[]);
        normal.Player.Faction=1;
        if (normal.Player.FreeBuild || normal.Player.FastBuild || normal.Research.TechLevel>=6) throw new Exception("Sandbox leaked");
        Console.WriteLine($"PASS standalone level {w.Research.TechLevel}, unpaid construction progress {s.Progress}, isolated normal world");
    }
}
