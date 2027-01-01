// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Runtime.Loader;
using Meitou.Content;
using Meitou.Data.Ogre;
using Meitou.Modding;
using Meitou.Simulation.Carriers;
using SkyFortressLab;

// Use installed libraries as readers. Never call the game entry point.
var engine = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    string file = Path.Combine(engine, name.Name + ".dll");
    return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
};
if (args.Length>=3 && args[2]=="--sandbox")
{
    SandboxChecks.Run(Path.GetFullPath(args[1]),args.ElementAtOrDefault(3),args.Contains("--prepare"));
    return;
}
if (args.Length>=4 && args[^2]=="--prepare") Assets.Prepare(args[^1],Path.GetFullPath(args[1]));
Checks.Run(Path.GetFullPath(args[1]));
if (args.Length > 2 && args[2]!="--prepare" && !string.IsNullOrEmpty(args[2])) PackageChecks.Run(args[2],args[1]);
else Console.WriteLine("SKIP native game checks (use -GameDir with Kenshi data)");

static class Checks
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    public static void Run(string folder)
    {
        // Match mod loading: install light collection before the first world tick.
        ShipLighting.Install(new HarmonyLib.Harmony("skyfortress.checks.lamps"));
        DeckFoundations.Install(new HarmonyLib.Harmony("skyfortress.checks.foundations"));
        var name = Path.GetFileName(folder);
        var header = ModHeader.TryRead(Path.Combine(folder, name + ".mod"));
        // Generated records are v16. The Steam FCS saves the same mod with a length-prefixed v17 header.
        Require(header?.FileType is 16 or 17, "FCS header rejected");
        var manifest = CodeModManifest.Read(Path.Combine(folder, "meitou.json"));
        Require(manifest.Id == Deck.ModId && ModApi.Supports(manifest.ApiVersion), "Incompatible manifest");
        var dll = Path.Combine(folder, manifest.Assemblies.Single());
        Require(File.ReadAllBytes(dll).SequenceEqual(File.ReadAllBytes(typeof(Preview).Assembly.Location)), "Stale assembly");
        Require(typeof(Preview).Assembly.GetType(manifest.Entry) == typeof(Preview) && new Preview() is IMod, "Entry mismatch");
        Console.WriteLine($"PASS {name} FCS header, API {manifest.ApiVersion}, entry and assembly");

        string[] assets = Directory.GetFiles(Path.Combine(folder, "buildings", "SkyFortress"), "*.mesh");
        Require(assets.Length >= 30, "Incomplete ship");
        foreach (var file in assets.Order(StringComparer.Ordinal))
        {
            using var mesh = OgreMeshReader.ReadFile(file);
            Require(mesh.SubMeshes.All(p=>p.MaterialName!="StaticObject"),"unbound "+file);
            int count = mesh.SubMeshes.Sum(part => part.Indices.Indices.Length);
            Require(count > 0 && count % 3 == 0, $"Invalid triangles in {file}");
            Console.WriteLine($"PASS {Path.GetFileName(file)} triangles={count / 3}");
        }

        var spaces = new CarrierSpaces();
        var other = CarrierId.Of("other", 1);
        spaces.SetFloors(other.Owner, [new CarrierFloor(other, Vector3.Zero, Quaternion.Identity, 0,
            [new FloorArea(new(-10), new(10))])]);
        var point = new Vector3(213, 16, -289);
        Vector3 last = default;
        for (int i = 0; i < 360; i++)
        {
            var pose = new Deck(new(87599.7f + i * 2, 3545.89f + i, 122867 - i),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, i * MathF.PI / 180));
            var p = pose.ToWorld(point);
            Require(Vector3.Distance(pose.ToLocal(p), point) < .03f, "Local position drift");
            spaces.SetFloors(Deck.Id.Owner, [pose.Floor(false)]);
            Require(spaces.OpenAt(p)?.Carrier == Deck.Id && spaces.Over(p), "Passenger lost");
            Require(spaces.OpenAt(p + Vector3.UnitY * 64) == null, "Cross-floor projection");
            Require(spaces.Over(pose.ToWorld(new(490, 16, 590))), "Bow shoulder missing");
            Require(spaces.Over(pose.ToWorld(new(240, 16, 550))), "Forward deck not restored");
            spaces.SetFloors(Deck.Id.Owner, [pose.Floor(true)]);
            Require(spaces.OpenAt(p) == null && spaces.ClosedAt(new(p.X, p.Z)), "Closed deck leakage");
            last = p;
        }
        spaces.SetFloors(Deck.Id.Owner, []);
        Require(!spaces.Over(last) && spaces.OpenAt(Vector3.Zero)?.Carrier == other, "Owner isolation");
        Console.WriteLine("PASS 360 carrier poses, floor selection, edge, closure and owner isolation");
        HoldChecks.Routes();
        var grid=new DeckRoutes();
        var store=new Vector3(-90,16,0);
        grid.Block(store,Quaternion.Identity,new(16));
        Queue<Vector3> path=new();
        Require(grid.Route(new(0,16,0),store,35,path) && path.Count>0 &&
            Vector3.Distance(path.Last(),store)<=35,"warehouse approach");
        Require(grid.Route(store,new(120,16,0),0,path) && path.Last()==new Vector3(120,16,0),"warehouse exit");
        Console.WriteLine("PASS warehouse route in both directions");
        grid.Clear();
        grid.Block(new(286,16,3),Quaternion.Identity,new(107,121));
        Require(grid.Route(new(201,16,253),new(221,16,88),0,path) && path.Count>0 &&
            path.All(p=>p.Z>128 || p.X<175) && path.Last().Z<=140,"blocked house click");
        Require(grid.Route(path.Last(),ShipView.Gate,0,path) && path.Last()==ShipView.Gate,"gate route");
        Console.WriteLine("PASS house click stops at accessible edge, then exits to gate");
        FlightChecks.Run();
        NavigationChecks.Run();
    }
}
