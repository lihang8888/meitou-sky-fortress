// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Modding;
using Meitou.Game.Host.Input;

namespace SkyFortressLab;

// UI reads published snapshots only. Flight owns all simulated movement.
public sealed class Preview : IMod
{
    private const string Usage = "skyfortress loft all|0..6 | terrace both|left|right|off | board|build|ramp|station|follow|lights|repath|rescue|cruise N|takeoff|land|fly|speed N|turn N|heading N|alt N|go [X Z]|stop|walk X Z|leave|status";
    private ModMesh[] parts = [];
    private bool drawFailed;

    public void Initialize(ModContext context)
    {
        if (context.Id != Deck.ModId) throw new InvalidDataException("Wrong carrier owner");
        var folder = Path.Combine(context.Folder, "buildings", "SkyFortress");
        string[] shell=["SkyFortress","SkyRim","SkyFortressHull","FBSkyEnvelope","FBSkyKeelIron","FBSkyOxide",
            "FBSkyScute","FBSkySheet","FBSkyPatch","FBSkyLowerAccent","FBSkyLowerCopper","FBSkyLowerGallery"];
        parts=shell.Select(name=>new ModMesh(Path.Combine(folder,name+".mesh"),Matrix4x4.Identity)).ToArray();
        if (parts.Any(p=>!File.Exists(p.Mesh))) throw new InvalidDataException("Incomplete ship assets");
        var root=Path.GetFullPath(Path.Combine(context.Folder,"..",".."));
        var install=Meitou.Content.GameInstall.IsValid(root) ? Meitou.Content.GameInstall.Open(root) :
            Meitou.Content.GameInstall.Locate();
        // Collect lights before the first world starts sampling sight.
        try { ShipLighting.Install(context.Harmony); }
        catch (Exception ex) { context.LogError($"Ship lighting hooks unavailable: {ex}"); }
        context.AddSystem("flight", _ => new Flight(context.Log)
            { Cabins=install==null ? null : new(install,context.Data,context.Log) }, SystemAnchor.End);
        context.AddConsoleCommand("skyfortress", Usage, "Sky Fortress: mobile base and flight controls.", Command);
        // Keep existing ships and their saved data available even if a
        // future host version no longer exposes the 0.49.1 build picker.
        CrewAccess.Install(context.Harmony);
        Flight.InstallGroundGuard(context.Harmony);
        CabinDrawing.Install(context.Harmony);
        try { DeckFoundations.Install(context.Harmony); }
        catch (Exception ex) { context.LogError($"Deck foundation clipping unavailable: {ex}"); }
        try { Flight.InstallBeds(context.Harmony); }
        catch (Exception ex) { context.LogError($"Deck bed hooks unavailable: {ex}"); }
        DeckGunnery.Install(context.Harmony,message=>context.LogError(message));
        try { DeckArmour.Install(context.Harmony); }
        catch (Exception ex) { context.LogError($"Ship projectile armour unavailable: {ex}"); }
        try { DeckPlacement.Install(context.Harmony,message=>context.Log(message)); }
        catch (Exception ex) { context.LogError($"Deck placement unavailable: {ex}"); }
        try { DeckSelection.Install(context.Harmony); }
        catch (Exception ex) { context.LogError($"Deck selection unavailable: {ex}"); }
        context.AddPlacementRule(new PlacementRule { Refuse = ShipTown.Refuse });
        BindControls(context);
        HighDeck lastCamp=HighDeck.Empty;
        int lastRoof=DeckPlacement.Roof;
        var rig=new Rig(folder,message=>context.LogError(message)){DrawCache=siteDraws};
        var range=new ModMesh(Path.Combine(folder,"PipeRange.mesh"),Matrix4x4.Identity);
        var pointer=new WalkPointer(context.Log);
        var bridge=new Bridge(context.Enqueue,()=>context.Tick){ReadSession=pointer.Session,Art=Path.Combine(context.Folder,"Instruments")};
        pointer.Controls=bridge;
        context.AddUi(bridge);
        try { DeckCamera.InstallPan(context.Harmony); }
        catch (Exception ex) { context.LogError($"Using native pan speed: {ex}"); }
        try { ShipMotion.Install(context.Harmony); }
        catch (Exception ex) { context.LogError($"Using native animation cadence: {ex}"); }
        try { ShipMotion.InstallTags(context.Harmony); }
        catch(Exception ex) { context.Log($"crew tag alignment unavailable: {ex.Message}"); }
        try { DeckSight.Install(context.Harmony); }
        catch(Exception ex) { context.LogError("Deck sight unavailable: "+ex); }
        try { DeckDefence.Install(context.Harmony); }
        catch(Exception ex) { context.Log($"deck defence unavailable: {ex.Message}"); }
        try { FlightTrace.Install(context.Harmony,context.Log); }
        catch (Exception ex) { context.LogError($"Flight trace unavailable: {ex}"); }
        context.AddCameraModifier(bridge);
        int viewedFloor=0;
        IReadOnlyDictionary<string,int>? shown=null;
        context.AddWorldPress(p=>bridge.Press(p) || Press(p,viewedFloor,shown,pointer,bridge.Cutaway));
        double reportIn=0,lastTime=double.NaN;
        long? lastWorld=null;
        context.AddFrame(frame =>
        {
            if (lastWorld!=frame.WorldNumber)
            {
                lastWorld=frame.WorldNumber;
                DeckPlacement.Roof=HighDeck.Top;
                DeckPlacement.Rooms=install==null ? null : new(install,context.Data);
                lastTime=double.NaN;
                poses.Clear();
                knownGuns=null;
                siteDraws.Clear();
            }
            DeckFoundations.Observe(frame.Snapshot);
            ShipMotion.Observe(frame.Snapshot.Extra<ShipView>());
            var poseNow=DrawPose(frame.PreviousSnapshot,frame.Snapshot,frame.Alpha);
            ShipMotion.Prepare(frame.PreviousSnapshot,frame.Snapshot,frame.Alpha,poseNow);
            DeckSelection.Observe(frame.Snapshot.Extra<ShipView>(),poseNow ?? default);
            if (poseNow is { } ship)
            {
                pointer.Update(frame,ship);
                bridge.Update(frame,ship,pointer.Followed,frame.BuildModeActive && pointer.Dragging);
                viewedFloor=frame.ViewedFloor;
                shown=frame.ShownFloors;
                if (DeckPlacement.Rooms is { } rooms) rooms.Viewed=viewedFloor;
                bridge.ObservePlant(pointer.SelectedSite);
                if (!bridge.Cutaway)
                {
                    var pipe=frame.BuildModeActive ? pointer.PipeGhost(frame.Snapshot) : null;
                    if (!frame.BuildModeActive && pointer.SelectedSite is { } id &&
                        frame.Snapshot.Buildings.FirstOrDefault(b=>b.Id==id) is
                            {Carrier:var carrier,Destroyed:false,Record:ShipTown.Tap or ShipTown.OilInlet} site && carrier==Deck.Id)
                        pipe=(site.Record,ship.ToWorld(site.CarriedAt));
                    if (pipe is { } terminal)
                    {
                        var pose=Matrix4x4.CreateScale(ShipTown.Radius/150f) *
                            Matrix4x4.CreateTranslation(terminal.At+Vector3.UnitY*1.8f);
                        context.Meshes.Draw("pipe-range",[range with {Transform=pose}],
                            terminal.Record==ShipTown.Tap ? new(.15f,.9f,1) : new(1,.55f,.15f));
                    }
                }
                var transform=ship.Transform;
                long hullStart=FlightTrace.Clock();
                if (!bridge.Cutaway) Draw(context,transform,frame.Snapshot.Extra<ShipView>()?.OpenWindows);
                long siteStart=FlightTrace.Clock();
                try { DrawSites(context,frame.Snapshot,frame.Alpha,transform,viewedFloor,shown,bridge.Cutaway); }
                finally { ShipLighting.HideDeckLamps=false; }
                if (frame.Snapshot.Extra<ShipView>() is { } view)
                {
                    reportIn-=frame.Seconds;
                    if (view.Underway && !frame.Paused && frame.Seconds>.05 && reportIn<=0)
                    {
                        context.Log($"flight frame tick={frame.Tick} ms={frame.Seconds*1000:F0} alpha={frame.Alpha:F3} pose={ship.Position} speed={view.Speed:F1} crew={view.Crew} camera={bridge.Camera.Label} {bridge.Camera.Diagnostics} ticks={frame.Snapshot.Tick-frame.PreviousSnapshot.Tick}");
                        reportIn=3;
                    }
                    if (frame.PreviousSnapshot.Extra<ShipView>() is { } last && !frame.Paused &&
                        (view.Extension!=last.Extension || view.Moor!=last.Moor || view.Fold!=last.Fold))
                    {
                        float Blend(float a,float b)=>a+(b-a)*frame.Alpha;
                        view=view with {
                            Extension=Blend(last.Extension,view.Extension), Moor=Blend(last.Moor,view.Moor),
                            Fold=Blend(last.Fold,view.Fold), Foot=view.Extension>0 ? view.Foot : last.Foot,
                            Anchors=view.Moor>0 ? view.Anchors : last.Anchors
                        };
                    }
                    double now=frame.PreviousSnapshot.Tick+
                        (frame.Snapshot.Tick-frame.PreviousSnapshot.Tick)*(double)frame.Alpha;
                    float elapsed=frame.Paused || double.IsNaN(lastTime) ? 0 :
                        (float)Math.Clamp((now-lastTime)*view.TickSeconds,0,1);
                    lastTime=now;
                    long rigStart=FlightTrace.Clock();
                    rig.Draw(context.Meshes,ship,view,frame.Snapshot,elapsed,bridge.Cutaway,frame.CameraEye,frame.CameraTarget,frame.Paused ? 0 : (float)frame.Seconds);
                    if (view.Sky!=lastCamp || lastRoof!=DeckPlacement.Roof)
                    {
                        if (lastRoof!=DeckPlacement.Roof || !lastCamp.Pieces.AsSpan().SequenceEqual(view.Sky.Pieces))
                            context.Log($"tick={frame.Tick} high deck draw built={view.Sky.Built.Length}/{view.Sky.Pieces.Length} rails={rig.VisibleRails}/{view.Sky.Rails.Count} loose={rig.LooseRails} roof={DeckPlacement.Roof}");
                        lastCamp=view.Sky;
                        lastRoof=DeckPlacement.Roof;
                    }
                    FlightTrace.Submit(frame.WorldNumber,frame.PreviousSnapshot,frame.Snapshot,frame.Alpha,
                        ship,hullStart,siteStart,rigStart,frame.Paused,bridge.Camera.Label);
                }
                return;
            }
            lastTime=double.NaN;
            siteDraws.Clear();
            pointer.Follow(null);
            bridge.Update(frame,null);
        });
        context.Log("Sky Fortress 0.22.23 ready. " + Usage);
    }

    // Keep a single DrawTurret source both before and after a gunner
    // takes the controls. Switching to a site-bound building changes
    // Meitou's mesh cache key and discards the last pose.
    readonly SiteDrawCache siteDraws=new();
    readonly Dictionary<string,float[]> poses=new();
    string[]? knownGuns;
    long lastFrameTick=-1;
    void DrawSites(ModContext context,WorldSnapshot snapshot,float alpha,Matrix4x4 transform,int floor,IReadOnlyDictionary<string,int>? shown,bool cut)
    {
        var view=snapshot.Extra<ShipView>();
        var houses=view?.Houses ?? [];
        var guns=view?.GunSites ?? [];
        if (snapshot.Tick<lastFrameTick) { poses.Clear(); siteDraws.Clear(); }
        lastFrameTick=snapshot.Tick;
        if (!ReferenceEquals(knownGuns,guns))
        {
            foreach(var id in poses.Keys.Where(k=>!guns.Contains(k)).ToArray()) poses.Remove(id);
            knownGuns=guns;
        }
        if (guns.Length!=0)
            for(int i=0;i<snapshot.Characters.Count;i++)
                if (snapshot.Characters[i].Turret is {Angles:{ } angles} gun && guns.Contains(gun.Key)) poses[gun.Key]=angles;
        foreach (var (offset,part) in siteDraws.Prepare(snapshot.Buildings))
        {
            var site=snapshot.Buildings[offset];
            if (!site.Stowed) continue;
            if (site.Parent is { } parent && houses.Contains(parent) &&
                site.Floor>(shown?.GetValueOrDefault(parent,floor) ?? floor)) continue;
            if (view!=null && DeckSelection.Hidden(site,view.Sky)) continue;
            var pose=part.Local*transform;
            string key=part.Key;
            if (site.Carrier==Hold.Id && !cut)
            {
                // Non-interactive view through a grating. HiddenCarriers
                // suppresses the actual selectable equipment upstairs.
                if (site.Complete) context.Meshes.DrawBuilding(part.Grate,site.Record,pose);
                continue;
            }
            ShipLighting.HideDeckLamps=cut && site.Carrier==Deck.Id;
            bool drawn=houses.Contains(site.Id)
                ? CabinDrawing.Draw(context.Meshes,site,pose,snapshot,part.Room)
                : guns.Contains(site.Id)
                ? context.Meshes.DrawTurret(key,site.Record,pose,poses.GetValueOrDefault(site.Id) ?? [],Deck.Id)
                : context.Meshes.DrawBuilding(key,site.Record,pose,null,site.Carrier.GetValueOrDefault(),site.Id);
            if (drawn && site.Carrier==Deck.Id && BallTurret.IsGun(site.Record))
            {
                float phase=view?.Spin(site.Id,snapshot.Tick-1d+alpha) ?? 0;
                var rotor=BarrelDrive.Rotor(site.Record,pose,poses.GetValueOrDefault(site.Id),phase);
                drawn=context.Meshes.DrawBuilding(part.Rotor,Rig.Fittings["BallRotor"],rotor,null,Deck.Id);
            }
            if (!drawn && !drawFailed)
            {
                context.LogError($"Cannot draw {site.Record} site={site.Id}");
                drawFailed=true;
            }
        }
    }

    static void BindControls(ModContext context)
    {
        void Bind(Key key,ActionKind action,string label,float value=0)
        {
            context.AddKeyAction("ship"+key,label,press=>
            {
                if (Active(press.Snapshot)==null || press.Frame==null || press.Frame.ModalOpen || press.Frame.TextInputFocused ||
                    press.Frame.BuildModeActive || press.Frame.DialogueOpen) return;
                var at=press.Frame.CameraTarget;
                Vector2 arg=action==ActionKind.Go ? new(at.X,at.Z) : new(value,0);
                press.Enqueue(new PilotCommand(action,CharacterId.None,arg) { Tick=press.Tick });
            },Binding.Of(key).With(KeyModifiers.Alt));
        }
        Bind(Key.X,ActionKind.Stop,"Ship stop");
        Bind(Key.T,ActionKind.Takeoff,"Ship take off");
        Bind(Key.L,ActionKind.Land,"Ship land");
        Bind(Key.B,ActionKind.Build,"Toggle deck building");
        Bind(Key.G,ActionKind.Go,"Fly to camera target");
        Bind(Key.H,ActionKind.Status,"Ship status");
        context.AddKeyAction("shipLoft","高架营地 · 逐层隐藏 / 恢复",press=>
        {
            if (press.Frame is not {ModalOpen:false,TextInputFocused:false,DialogueOpen:false} ||
                press.Snapshot.Extra<ShipView>()?.Sky is not {Levels.Length:>0} sky) return;
            int roof=DeckPlacement.Roof;
            if (roof==16) { DeckPlacement.Roof=HighDeck.Top;return; }
            int level=sky.Levels.Where(l=>l.Height<=roof).Select(l=>l.Height).DefaultIfEmpty(16).Max();
            DeckPlacement.Roof=sky.Levels.Where(l=>l.Height<level).Select(l=>l.Height).DefaultIfEmpty(16).Max();
        },Binding.Of(Key.U).With(KeyModifiers.Alt));
    }

    int[]? lastOpenings;
    ModMesh[] surfaces=[],draw=[];
    internal static IEnumerable<(int Column,int Row,int Count)> SolidRuns(int[] openings)
    {
        for(int row=0;row<openings.Length;row++)
        {
            for(int x=0;x<Deck.Columns;)
            {
                if ((openings[row]&(1<<x))!=0) { x++; continue; }
                int first=x++;
                while(x<Deck.Columns && (openings[row]&(1<<x))==0) x++;
                yield return (first,row,x-first);
            }
        }
    }
    private void Draw(ModContext context,Matrix4x4 transform,int[]? openings)
    {
        if (!ReferenceEquals(openings,lastOpenings) || surfaces.Length==0)
        {
            lastOpenings=openings;
            var folder=Path.GetDirectoryName(parts[0].Mesh)!;
            surfaces=openings==null || !openings.Any(row=>row!=0) ? parts :
                [..parts.Skip(1),..SolidRuns(openings).Select(r=>new ModMesh(
                    Path.Combine(folder,$"SkyRow{r.Count}.mesh"),
                    Matrix4x4.CreateTranslation(r.Column*80-520,0,r.Row*80-600)))];
            draw=new ModMesh[surfaces.Length];
        }
        for(int i=0;i<draw.Length;i++) draw[i]=surfaces[i] with {Transform=surfaces[i].Transform*transform};
        context.Meshes.Draw("sky-fortress",draw);
    }

    internal static Deck? DrawPose(WorldSnapshot previous,WorldSnapshot snapshot,float alpha)
    {
        if (Active(snapshot) is not { } current) return null;
        var before=Active(previous) ?? current;
        return Blend(before,current,alpha);
    }

    internal static Deck Blend(CarrierFloor before,CarrierFloor current,float alpha)=>
        new(Meitou.Simulation.Session.Interp.Lerp(before.Position,current.Position,alpha),
            Quaternion.Slerp(before.Rotation,current.Rotation,alpha));

    private static CarrierFloor? Active(WorldSnapshot snapshot)
        => snapshot.CarrierFloors.FirstOrDefault(f => f.Carrier == Deck.Id);

    internal static Vector2 Formation(Vector2 centre,int index,int terraces=0)
    {
        if (index==0) return centre;
        int row=(int)MathF.Ceiling((MathF.Sqrt(index+1)-1)/2);
        int edge=index-(2*row-1)*(2*row-1);
        int side=edge/(2*row), offset=edge%(2*row)-row;
        Vector2 d=side switch
        {
            0=>new(offset,-row), 1=>new(row,offset), 2=>new(-offset,row), _=>new(-row,-offset)
        };
        return Flight.InBounds(centre+d*14,terraces) ? centre+d*14 : centre;
    }

    static bool RampHit(UiPickContext pick,Deck deck,out Vector3 point)
    {
        point=default;
        if (pick.Purpose!=UiPickPurpose.Target ||
            pick.Snapshot.Extra<ShipView>() is not {Parked:true,Ramp:true,Extension:1} s) return false;
        var delta=deck.ToLocal(s.Foot)-ShipView.Gate;
        if (delta.Z<1) return false;
        var normal=new Vector3(0,delta.Z,-delta.Y);
        var origin=deck.ToLocal(pick.Origin)-ShipView.Gate;
        var ray=Vector3.Transform(pick.Direction,Quaternion.Conjugate(deck.Rotation));
        float distance=-Vector3.Dot(normal,origin)/Vector3.Dot(normal,ray);
        if (!float.IsFinite(distance) || distance<=0) return false;
        var hit=origin+distance*ray;
        point=ShipView.Gate+hit;
        return Math.Abs(hit.X)<=19 && hit.Z>=0 && hit.Z<=delta.Z+10 && !pick.Obscured(distance);
    }

    public static bool Press(UiPickContext pick,int floorIndex=0,IReadOnlyDictionary<string,int>? shown=null)=>
        Press(pick,floorIndex,shown,null);

    // Meitou offers GroundPress only after its ordinary object picker
    // declined the click. Do not turn a missed console into a deck walk.
    static bool ConsolePress(UiPickContext pick,Deck deck,float floorHit)
    {
        string? key=null;
        bool complete=false;
        float nearest=floorHit;
        foreach(var site in pick.Snapshot.Buildings)
        {
            if (site.Carrier!=Deck.Id || site.Destroyed || site.Hibernated ||
                !BallTurret.IsGun(site.Record)) continue;
            var inv=Quaternion.Conjugate(deck.Rotation*site.CarriedTurn);
            var origin=Vector3.Transform(pick.Origin-deck.ToWorld(site.CarriedAt),inv);
            var dir=Vector3.Transform(pick.Direction,inv);
            float first=0,last=nearest;
            bool Slab(float o,float d,float min,float max)
            {
                if (MathF.Abs(d)<1e-6f) return o>=min && o<=max;
                float a=(min-o)/d,b=(max-o)/d;
                first=Math.Max(first,Math.Min(a,b));
                last=Math.Min(last,Math.Max(a,b));
                return last>=first;
            }
            if (!Slab(origin.X,dir.X,-8,8) || !Slab(origin.Z,dir.Z,-3,7) ||
                !Slab(origin.Y,dir.Y,0,14) || first>=nearest || pick.Obscured(first)) continue;
            key=site.Id;
            complete=site.Complete;
            nearest=first;
        }
        if (key==null) return false;
        if (complete)
            pick.Enqueue(new Meitou.Simulation.Production.UseTurretOrder(pick.Selected,key){Tick=pick.Tick,Clicked=true});
        else
            pick.Enqueue(new Meitou.Simulation.Construction.BuildOrder(pick.Selected,key){Tick=pick.Tick,Clicked=true});
        return true;
    }

    internal static bool Press(UiPickContext pick,int floorIndex,IReadOnlyDictionary<string,int>? shown,WalkPointer? pointer,bool cut=false)
    {
        if (pick.Purpose!=UiPickPurpose.Target || pick.Selected.Count==0 ||
            Active(pick.Snapshot) is not { } floor || pick.Snapshot.Extra<ShipView>() is not { } ship) return false;
        var deck=new Deck(floor.Position,floor.Rotation);
        bool allAboard=pick.Selected.All(id=>ship.Riders.Contains(id));
        if (!ship.Parked && !allAboard) return false;
        Vector3 point=default;
        bool ramp=!cut && RampHit(pick,deck,out point);
        Vector2 goal=default;
        float? cabinY=null;
        if (!ramp)
        {
            float t=float.PositiveInfinity;
            bool hitDeck=!cut && Flight.PickWalk(deck,pick.Origin,pick.Direction,out goal,out t,ship.Stairs,ship.Terraces);
            if (!cut && ship.Sky.Pick(deck,pick.Origin,pick.Direction,t,out var high,out float highHit))
            {
                goal=new(high.X,high.Z);
                cabinY=high.Y;
                t=highHit;
                hitDeck=true;
            }
            if (Hold.Pick(deck,pick.Origin,pick.Direction,ship.Links,cut,out var lower,out float lowerHit) && lowerHit<t)
            {
                goal=new(lower.X,lower.Z);
                // The short exterior landing is still part of the deck.
                if (Hold.On(lower,ship.Links)) cabinY=lower.Y;
                t=lowerHit;
            }
            else if (!cut && CabinNavigation.Pick(ship.Rooms,deck,pick.Origin,pick.Direction,floorIndex,out var cabin,out var roomHit,shown)
                && roomHit<=t+.25f)
            {
                goal=new(cabin.X,cabin.Z);
                cabinY=cabin.Y;
                t=roomHit;
            }
            else if (!hitDeck)
                // Let Meitou resolve a real ground move. Flight routes its
                // passengers via the bow and resumes the order at the foot.
                return allAboard && !(ship.Parked && ship.Ramp && ship.Extension>=1);
            point=new(goal.X,cabinY ?? Deck.Height(goal.X,goal.Y,ship.Stairs),goal.Y);
            if (!cut && cabinY==null && ConsolePress(pick,deck,t)) return true;
            bool below=!cut && cabinY!=null && Hold.Below(point) && point.Y<=-16;
            bool blocked=below ? CabinDrawing.PassageBlocked(pick,t,ship.Houses) :
                pointer?.Blocked(pick,t,deck,ship,point,cabinY!=null) ?? pick.Obscured(t);
            if (blocked && (!ship.Sky.Upper(point) || pick.Obscured(Math.Max(0,t-3)))) return allAboard;
        }

        for(int i=0;i<pick.Selected.Count;i++)
        {
            var id=pick.Selected[i];
            var action=!ramp ? ActionKind.Walk : ship.Riders.Contains(id) ? ActionKind.Leave : ActionKind.Board;
            var target=ramp ? default : Formation(goal,i,ship.Terraces);
            float? height=cabinY;
            if (i>0 && cabinY!=null && Hold.Below(point))
            {
                if (!Hold.Inside(target.X,target.Y,ship.Links) || Math.Abs(Hold.Height(target.X,target.Y)-point.Y)>10) target=goal;
                height=Hold.Height(target.X,target.Y);
            }
            else if (i>0 && ship.Sky.Upper(point))
            {
                var p=point+new Vector3((i%3-1)*10,0,(i/3+1)*10);
                target=ship.Sky.Upper(p) ? new(p.X,p.Z) : goal;
            }
            else if (i>0 && cabinY is { } y)
            {
                var spot=CabinNavigation.Formation(ship.Rooms,new(goal.X,y,goal.Y),target);
                target=new(spot.X,spot.Z);
                height=spot.Y;
            }
            pick.Enqueue(new PilotCommand(action,id,target){Tick=pick.Tick,CabinY=height,Append=pick.Shift && !ramp});
        }
        pointer?.Mark(deck,point);
        return true;
    }

    private string Command(ConsoleCommandContext command)
    {
        var args = command.Arguments;
        var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "status";
        var floor=Active(command.Snapshot);
        int terraces=command.Snapshot.Extra<ShipView>()?.Terraces ?? 0;
        if (mode=="loft")
        {
            if (args.Count!=2) return "skyfortress loft all|0|1|2|3|4|5|6";
            if (args[1]=="all") DeckPlacement.Roof=HighDeck.Top;
            else if (int.TryParse(args[1],out int n) && n is >=0 and <=6)
                DeckPlacement.Roof=n==0 ? 16 : 60+40*n;
            else return "skyfortress loft all|0|1|2|3|4|5|6";
            return "高架显示至 "+args[1]+"。";
        }
        if (mode=="terrace")
        {
            if (floor==null) return "Build a Sky Fortress first.";
            int mask=args.Count==2 ? args[1].ToLowerInvariant() switch
                { "left"=>1,"right"=>2,"both"=>3,"off"=>0,_=>-1 } : -1;
            if (mask<0) return "skyfortress terrace both|left|right|off";
            command.Enqueue(new TerraceOrder(mask){Tick=command.Tick});
            return "露台设置已提交，请查看游戏提示。";
        }
        if (Enum.TryParse<ActionKind>(mode,true,out var action) && Enum.IsDefined(action) && char.IsLetter(mode[0]))
        {
            if (floor==null) return "Build a Sky Fortress first.";
            bool Number(int i,out float n)
            {
                n=0;
                return args.Count>i && float.TryParse(args[i],NumberStyles.Float,CultureInfo.InvariantCulture,out n) &&
                    float.IsFinite(n) && MathF.Abs(n)<=150000;
            }
            Vector2 goal=default;
            if (action==ActionKind.Go && args.Count==1) goal=new(command.Target.X,command.Target.Z);
            else if (action is ActionKind.Walk or ActionKind.Go)
            {
                if (args.Count!=3 || !Number(1,out goal.X) || !Number(2,out goal.Y)) return Usage;
                if (action==ActionKind.Walk && !Flight.InBounds(goal,terraces)) return "Choose a point on a deck or stair.";
            }
            else if (action is ActionKind.Cruise or ActionKind.Alt or ActionKind.Speed or ActionKind.Turn or ActionKind.Heading or ActionKind.Rise or ActionKind.Throttle)
            {
                if (args.Count!=2 || !Number(1,out goal.X)) return Usage;
            }
            else if (args.Count!=1) return Usage;
            if (action is ActionKind.Walk or ActionKind.Board or ActionKind.Leave)
            {
                if (command.Selected.Count==0) return "Select your crew first.";
                for (int i=0;i<command.Selected.Count;i++)
                    command.Enqueue(new PilotCommand(action,command.Selected[i],action==ActionKind.Walk ? Formation(goal,i,terraces) : goal) { Tick=command.Tick });
            }
            else command.Enqueue(new PilotCommand(action,CharacterId.None,goal) { Tick=command.Tick });
            return $"Sky Fortress: {mode} queued. Unpause to apply.";
        }
        return Usage;
    }
}
