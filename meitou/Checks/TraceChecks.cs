// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using SkyFortressLab;

static class TraceChecks
{
    internal static void Run()
    {
        var patch=new Harmony("skyfortress.checks.trace");
        var lines=new List<string>();
        try { FlightTrace.Install(patch,lines.Add); }
        finally { patch.UnpatchAll(patch.Id); }
        lines.Clear();
        var rt=typeof(ModMeshes).Assembly.GetTypes().Single(t=>t.Name=="CharacterRenderer");
        var bound=FlightTrace.Bind(rt);
        // Exercise the real field layout without starting the engine or a GPU.
        static object Blank(Type t)
        {
            var instance=RuntimeHelpers.GetUninitializedObject(t);
            GC.SuppressFinalize(instance);
            return instance;
        }
        static void Set(object o,string name,object value)=>AccessTools.Field(o.GetType(),name).SetValue(o,value);
        var host=Blank(rt);
        var lt=AccessTools.Field(rt,"_live").FieldType.GetElementType()!;
        var live=Array.CreateInstance(lt,77);
        Set(host,"_live",live);
        Set(host,"_characterCount",live.Length);
        Set(host,"_updateStamp",77L);
        var prev=new Deck(new(800,0,100),Quaternion.Identity);
        var ship=prev with { Position=prev.Position+Vector3.UnitX*5 };
        var crew=new CrewInfo[29];
        for(int i=0;i<live.Length;i++)
        {
            var id=new CharacterId(i,1);
            var local=new Vector3(i*3,1,i*2);
            if(i<crew.Length) crew[i]=new(id,local,false,false,false,0,default);
            var entry=Blank(lt);
            Set(entry,"Character",id);
            Set(entry,"World",Matrix4x4.CreateTranslation(ship.ToWorld(local)+Vector3.UnitY));
            Set(entry,"MustPose",true);
            Set(entry,"Repose",true);
            var state=Blank(AccessTools.Field(lt,"State").FieldType);
            Set(state,"Posed",77L);
            Set(entry,"State",state);
            live.SetValue(entry,i);
        }
        var index=new CrewIndex(Array.ConvertAll(crew,r=>r.Id));
        var reversed=crew.Reverse().ToArray();
        var priorIndex=new CrewIndex(Array.ConvertAll(reversed,r=>r.Id));
        if (index.Find(new(12,2))!=-1 || index.Find(new(77,1))!=-1 ||
            index.Find(crew[12].Id)!=12 || priorIndex.Find(crew[12].Id)!=16)
            throw new Exception("recycled crew identity or reordered manifest");
        var reordered=new FlightTrace.Sample{Period=16,Tick=1,Alpha=.5f};
        FlightTrace.Scan(host,bound.Info(host),bound.Read,crew,reversed,ship,prev,ref reordered,index,priorIndex);
        if (reordered.Matched!=29 || reordered.Gap!=0) throw new Exception("indexed roster mismatch");
        Console.WriteLine("PASS crew index ignores reused slots and matches reordered previous snapshot");
        FlightTrace.Sample Frame(int tick)
        {
            var s=new FlightTrace.Sample{Period=16,Tick=tick,Alpha=.5f};
            FlightTrace.Scan(host,bound.Info(host),bound.Read,crew,crew,ship,prev,ref s,index,index);
            return s;
        }
        var clean=Frame(1);
        if(clean.Matched!=29 || clean.Still!=29 || clean.Gap!=0 || clean.Stale!=0 || clean.Forced!=29)
            throw new Exception($"clean sample {clean}");
        var history=new FlightTrace.History();
        Action<string> ignore=static _=>{};
        for(int i=0;i<1500;i++) history.Push(Frame(i),ignore);
        long bytes=GC.GetAllocatedBytesForCurrentThread();
        long at=Stopwatch.GetTimestamp();
        for(int i=0;i<10000;i++) history.Push(Frame(i),ignore);
        double us=Stopwatch.GetElapsedTime(at).TotalMicroseconds/10000;
        double alloc=(GC.GetAllocatedBytesForCurrentThread()-bytes)/10000.0;
        history.Reset();
        for(int i=0;i<9;i++) history.Push(Frame(i),lines.Add);
        var bad=live.GetValue(5)!;
        Set(bad,"World",Matrix4x4.CreateTranslation(prev.ToWorld(crew[5].Local)));
        Set(bad,"Repose",false);
        var held=Blank(AccessTools.Field(lt,"State").FieldType);
        Set(held,"Posed",74L);
        Set(bad,"State",held);
        live.SetValue(bad,5);
        var hidden=live.GetValue(6)!;
        Set(hidden,"OffScreen",true);
        Set(hidden,"World",Matrix4x4.Identity);
        live.SetValue(hidden,6);
        var drift=Frame(9);
        if(drift.Gap!=5 || drift.Lag!=5 || drift.StillGap!=5 || drift.Age!=3 || drift.Skipped!=1 ||
            drift.Stale!=1 || drift.Matched!=28 || drift.Worst!=crew[5].Id) throw new Exception("trace drift");
        history.Push(drift,lines.Add);
        for(int i=10;i<=12;i++) history.Push(Frame(i),lines.Add);
        history.Flush(lines.Add);
        if(lines.Count!=2 || !lines[0].Contains("event=drift") || !lines[0].Contains(" | -4,5,") ||
            !lines[0].Contains(" | 3,12,") || !lines[1].Contains("held3frames=4")) throw new Exception("trace window");
        Console.WriteLine($"PASS flight trace hooks and CPU rows, 50cm lag, pose stall, hidden actor, 4+1+3 ring. Synthetic 77 actors / 29 crew: {us:F2} us, {alloc:F1} bytes per scan including summaries without I/O");
    }
}
