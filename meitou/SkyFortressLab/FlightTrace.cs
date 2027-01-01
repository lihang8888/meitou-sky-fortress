// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Linq.Expressions;
using System.Numerics;
using System.Text;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace SkyFortressLab;

// Join the carrier submission and the CPU renderer inside a single host frame.
// No live game objects are retained in the history, and nothing writes to poses.
internal static class FlightTrace
{
    internal readonly record struct Row(CharacterId? Id,Vector3 At,bool OffScreen,bool Portrait,bool Frozen,
        bool Anchored,bool Ragdoll,bool Forced,bool Repose,long Posed);
    internal readonly record struct Render(int Count,long Stamp,double Update,double Pose,double Draw);
    internal struct Sample
    {
        internal long Tick;
        internal string? Camera;
        internal CharacterId Oldest;
        internal int Step,Updates,Matched,Still,Stale,Forced,Skipped,Age,Gc;
        internal float Speed,Alpha,Gap,Lag,StillGap,CorrectionY,TagCorrection;
        internal int Tags;
        internal double Period,Cpu,Sim,Move,Crew,Hull,Sites,Rig,Update,Pose,Draw;
        internal CharacterId Worst;
        internal bool Valid;
        internal void Compare(Row row,long stamp,CrewInfo old,CrewInfo now,Deck ship,Deck before)
        {
            if (row.OffScreen || row.Portrait || row.Anchored || row.Ragdoll || row.Frozen ||
                old.Crossing || now.Crossing || old.Id!=now.Id || row.Id!=now.Id) return;
            Matched++;
            if (row.Forced) Forced++;
            if (!row.Repose) Skipped++;
            if (row.Posed!=stamp)
            {
                Stale++;
                if (row.Posed>0 && row.Posed<stamp && stamp-row.Posed>Age)
                {
                    Age=(int)Math.Min(999,stamp-row.Posed);
                    Oldest=now.Id;
                }
            }
            // Animation lowering, IK and asset-specific sole offsets affect Y.
            // Compare XZ against the same interpolated deck used by the hull.
            var expected=ship.ToWorld(old.Local+(now.Local-old.Local)*Alpha);
            var error=(expected-row.At) with {Y=0};
            float gap=error.Length();
            if (Vector3.DistanceSquared(old.Local,now.Local)<.0001f)
            {
                Still++;
                StillGap=Math.Max(StillGap,gap);
            }
            if (gap<=Gap) return;
            var travel=(ship.ToWorld(old.Local)-before.ToWorld(old.Local)) with {Y=0};
            Gap=gap;Worst=now.Id;
            Lag=travel.LengthSquared()>.0001f ? Vector3.Dot(error,Vector3.Normalize(travel)) : 0;
        }
    }

    // Compile once. Neither FieldInfo.GetValue nor per-character patch calls
    // belong in the draw loop. Names are checked against the installed DLL.
    internal static (Func<object,Render> Info,Func<object,int,Row> Read) Bind(Type renderer)
    {
        var obj=Expression.Parameter(typeof(object));
        var n=Expression.Parameter(typeof(int));
        var host=Expression.Convert(obj,renderer);
        Expression Field(Expression x,string name)=>Expression.Field(x,AccessTools.Field(x.Type,name)
            ?? throw new MissingFieldException(x.Type.FullName,name));
        var array=Field(host,"_live");
        var len=Expression.Call(typeof(Math),"Min",null,Field(host,"_characterCount"),Expression.ArrayLength(array));
        var info=Expression.Lambda<Func<object,Render>>(
            Expression.New(typeof(Render).GetConstructors().Single(),len,Field(host,"_updateStamp"),
                Expression.Property(host,"LastUpdateMs"),Expression.Property(host,"LastPoseMs"),
                Expression.Property(host,"LastDrawCpuMs")),obj).Compile();
        var live=Expression.ArrayAccess(array,n);
        Expression F(string name)=>Field(live,name);
        var row=Expression.New(typeof(Row).GetConstructors().Single(),F("Character"),
            Expression.Property(F("World"),"Translation"),F("OffScreen"),F("PortraitOnly"),F("Frozen"),
            Expression.Property(F("Anchor"),"HasValue"),Expression.NotEqual(F("Bones"),Expression.Constant(null,F("Bones").Type)),
            F("MustPose"),F("Repose"),Field(F("State"),"Posed"));
        var read=Expression.Lambda<Func<object,int,Row>>(Expression.Condition(
            Expression.AndAlso(Expression.Property(F("Character"),"HasValue"),
                Expression.NotEqual(F("State"),Expression.Constant(null,F("State").Type))),
            row,Expression.Default(typeof(Row))),obj,n).Compile();
        return (info,read);
    }

    static Func<object,Render>? info;
    static Func<object,int,Row>? read;
    static Action<string>? report;
    static volatile bool enabled;
    static object? renderer;
    static long start,previous,world=-1,lastTick=-1;
    static int gc;
    static Sample sample;
    static Deck ship,before;
    static CrewInfo[] crew=[],prior=[];
    static CrewIndex? index,priorIndex;
    static long total,movement,people;
    static readonly History history=new();
    internal static void Install(Harmony harmony,Action<string> log)
    {
        report=log;
        var assembly=typeof(ModMeshes).Assembly;
        var r=assembly.GetTypes().Single(t=>t.Name=="CharacterRenderer");
        var loop=assembly.GetTypes().Single(t=>t.Name=="GameLoop");
        (info,read)=Bind(r);
        harmony.Patch(AccessTools.Method(loop,"Frame",Type.EmptyTypes),
            prefix:new HarmonyMethod(typeof(FlightTrace),nameof(Begin)),
            postfix:new HarmonyMethod(typeof(FlightTrace),nameof(End)));
        harmony.Patch(AccessTools.Method(r,"Update",[typeof(Vector3)]),
            postfix:new HarmonyMethod(typeof(FlightTrace),nameof(Rendered)));
        enabled=true;
        log("flight trace enabled: CPU frame, simulation, ship submissions, live actor XZ and pose stamp");
    }

    static double Ms(long ticks)=>ticks*1000.0/Stopwatch.Frequency;
    internal static long Clock()=>enabled ? Stopwatch.GetTimestamp() : 0;
    internal static void Simulation(long from,long move,long moved,long walk,long walked)
    {
        if (from==0) return;
        Interlocked.Add(ref total,Stopwatch.GetTimestamp()-from);
        Interlocked.Add(ref movement,moved-move);
        Interlocked.Add(ref people,walked-walk);
    }
    static void Begin()
    {
        if (!enabled) return;
        start=Stopwatch.GetTimestamp();
        sample=default;
        renderer=null;
        gc=GC.CollectionCount(0);
    }

    static void Rendered(object __instance)
    {
        if (!enabled || start==0) return;
        renderer=__instance;
        sample.Updates++;
    }

    internal static void Submit(long number,WorldSnapshot old,WorldSnapshot current,float alpha,Deck pose,
        long hull,long sites,long rig,bool paused,string camera)
    {
        if (!enabled || start==0 || paused || current.Extra<ShipView>() is not {Underway:true} view ||
            old.Extra<ShipView>() is not { } last || view.Roster.Length==0) return;
        if (world!=number)
        {
            world=number;
            lastTick=-1;
            history.Reset();
        }
        sample.Valid=true;
        sample.Camera=camera;
        sample.Tick=current.Tick;
        sample.Step=lastTick<0 ? 0 : (int)(current.Tick-lastTick);
        lastTick=current.Tick;
        sample.Alpha=alpha;sample.Speed=view.Speed;
        sample.Hull=Ms(sites-hull);sample.Sites=Ms(rig-sites);sample.Rig=Ms(Stopwatch.GetTimestamp()-rig);
        crew=view.Roster;prior=last.Roster;
        index=view.Index;priorIndex=last.Index;
        ship=pose;before=new(last.Position,Quaternion.CreateFromAxisAngle(Vector3.UnitY,last.Yaw));
    }

    internal static void Scan(object host,Render render,Func<object,int,Row> get,CrewInfo[] now,CrewInfo[] old,
        Deck deck,Deck prev,ref Sample value,CrewIndex? currentIndex=null,CrewIndex? previousIndex=null)
    {
        value.Update=render.Update;value.Pose=render.Pose;value.Draw=render.Draw;
        for(int i=0;i<render.Count;i++)
        {
            var row=get(host,i);
            if (row.Id is not { } id || row.OffScreen || row.Portrait) continue;
            int j=CrewIndex.Find(currentIndex,now,id);
            if (j<0) continue;
            int k=j<old.Length && old[j].Id==id ? j : CrewIndex.Find(previousIndex,old,id);
            if (k>=0) value.Compare(row,render.Stamp,old[k],now[j],deck,prev);
        }
    }

    static void End()
    {
        if (!enabled || start==0) return;
        try
        {
            long finish=Stopwatch.GetTimestamp();
            sample.Cpu=Ms(finish-start);
            sample.CorrectionY=ShipMotion.TakeVerticalCorrection();
            (sample.Tags,sample.TagCorrection)=ShipMotion.TakeTags();
            sample.Period=previous==0 ? sample.Cpu : Ms(finish-previous);
            previous=sample.Valid ? finish : 0;
            sample.Gc=GC.CollectionCount(0)-gc;
            sample.Sim=Ms(Interlocked.Exchange(ref total,0));
            sample.Move=Ms(Interlocked.Exchange(ref movement,0));
            sample.Crew=Ms(Interlocked.Exchange(ref people,0));
            if (!sample.Valid)
            {
                history.Flush(report!);
                lastTick=-1;
                return;
            }
            // Multiple world updates (e.g. editing or loading) cannot be
            // unambiguously paired. Mark the frame instead of reusing data.
            if (sample.Updates==1 && renderer!=null)
                Scan(renderer,info!(renderer),read!,crew,prior,ship,before,ref sample,index,priorIndex);
            history.Push(sample,report!);
        }
        catch(Exception e)
        {
            enabled=false;
            report?.Invoke($"flight trace disabled: {e.GetType().Name} {e.Message}");
        }
        finally { renderer=null;crew=prior=[];index=priorIndex=null;start=0; }
    }

    internal sealed class History
    {
        readonly Sample[] ring=new Sample[8];
        readonly int[] histogram=new int[252];
        int written,count,slow,empty,stale,matched,skipped,held,still,forced,maxAge,gcs,after=-1;
        double elapsed,cooldown,peak,sim,move,crewMs,submit,update,pose,draw;
        float gap,idleGap,correctionY,tagCorrection;
        int tags;
        string trigger="";
        internal void Reset()
        {
            Clear();
            written=0;after=-1;cooldown=0;
        }
        void Clear()
        {
            count=slow=empty=stale=matched=skipped=held=still=forced=maxAge=gcs=0;
            elapsed=peak=sim=move=crewMs=submit=update=pose=draw=0;
            gap=idleGap=correctionY=tagCorrection=0;
            tags=0;
            Array.Clear(histogram);
        }
        internal void Push(Sample f,Action<string> log)
        {
            ring[written++%ring.Length]=f;
            double period=f.Period;
            elapsed+=period;
            cooldown-=period;
            count++;
            histogram[Math.Clamp((int)Math.Ceiling(period),0,251)]++;
            peak=Math.Max(peak,period);
            if (period>=50) slow++;
            if (f.Matched==0) empty++;
            if (f.Age>=3) held++;
            stale+=f.Stale;matched+=f.Matched;skipped+=f.Skipped;
            still+=f.Still;forced+=f.Forced;gcs+=f.Gc;
            maxAge=Math.Max(maxAge,f.Age);
            correctionY=Math.Max(correctionY,f.CorrectionY);
            tags+=f.Tags;
            tagCorrection=Math.Max(tagCorrection,f.TagCorrection);
            gap=Math.Max(gap,f.Gap);idleGap=Math.Max(idleGap,f.StillGap);
            sim=Math.Max(sim,f.Sim);move=Math.Max(move,f.Move);crewMs=Math.Max(crewMs,f.Crew);
            submit=Math.Max(submit,f.Hull+f.Sites+f.Rig);
            update=Math.Max(update,f.Update);pose=Math.Max(pose,f.Pose);draw=Math.Max(draw,f.Draw);
            if (after>0)
            {
                if (--after==0) Burst(log);
            }
            else if (cooldown<=0 && (f.Gap>=.8f || f.Age>=3 || f.Cpu>=50 || period>=50))
            {
                trigger=f.Gap>=.8f ? "drift" : f.Age>=3 ? "pose" : "slow";
                after=3;
            }
            if (elapsed>=6000) Summary(log);
        }

        void Burst(Action<string> log)
        {
            var text=new StringBuilder("flight trace event=").Append(trigger)
                .Append(" columns=relative,tick,step,alpha,speed,periodMs,loopMs,simMs,moveMs,crewMs,hullMs,sitesMs,rigMs,updateMs,poseMs,drawMs,gc,updates,matched,still,forced,skipped,stale,age,maxCm,lagCm,stillCm,id,oldest,camera");
            int at=written-1-(3-after);
            for(int i=Math.Max(0,at-4);i<written;i++)
            {
                var f=ring[i%ring.Length];
                text.Append(System.Globalization.CultureInfo.InvariantCulture,
                    $" | {i-at},{f.Tick},{f.Step},{f.Alpha:F3},{f.Speed:F1},{f.Period:F1},{f.Cpu:F1},{f.Sim:F2},{f.Move:F2},{f.Crew:F2},{f.Hull:F2},{f.Sites:F2},{f.Rig:F2},{f.Update:F2},{f.Pose:F2},{f.Draw:F2},{f.Gc},{f.Updates},{f.Matched},{f.Still},{f.Forced},{f.Skipped},{f.Stale},{f.Age},{f.Gap*10:F2},{f.Lag*10:F2},{f.StillGap*10:F2},{f.Worst},{f.Oldest},{f.Camera}");
            }
            log(text.ToString());
            after=-1;
            cooldown=5000;
        }

        void Summary(Action<string> log)
        {
            int p=0,n=0;
            while(p<251 && (n+=histogram[p])*100<count*95) p++;
            var f=ring[(written-1)%ring.Length];
            log($"flight trace tick={f.Tick} camera={f.Camera} speed={f.Speed:F1} frames={count} slow50={slow} period95ms={p} peakMs={peak:F1} gc={gcs} unsampled={empty} matched={matched} still={still} maxCm={gap*10:F2} stillMaxCm={idleGap*10:F2} correctedYCm={correctionY:F1} tagAnchors={tags} correctedTagCm={tagCorrection:F1} forced={forced} skipped={skipped} stale={stale} ageMax={maxAge} held3frames={held} maxMs(sim/move/crew/submit/update/pose/draw)={sim:F2}/{move:F2}/{crewMs:F2}/{submit:F2}/{update:F2}/{pose:F2}/{draw:F2}");
            Clear();
        }
        internal void Flush(Action<string> log)
        {
            if (written==0) return;
            if (after>=0) Burst(log);
            if (count!=0) Summary(log);
            Reset();
        }
    }
}
