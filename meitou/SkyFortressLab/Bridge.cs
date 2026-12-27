// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using Meitou.Game.Host.Input;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace SkyFortressLab;

// Host-side state only. Never keep a ModFrame, a live site or a World here.
public sealed partial class Bridge(Action<SimCommand> enqueue,Func<long> tick) : IUiExtension, ICameraModifier
{
    public string Id => Deck.ModId;
    public int Priority => 20;
    public bool Drive {get; private set;}
    ShipView? ship;
    CharacterId[] selected=[];
    internal DeckCamera Camera {get;private set;}=new();
    DeckCamera camera=>Camera;
    internal bool Cutaway {get;private set;}
    bool autoSection=true,resetFloor;
    enum Zone { Outside, Landing, Inside }
    (CharacterId Id,Zone Area,bool Following,Vector3? ExitGoal)? observed;

    // A manual section change is a peek. Keep it until the next threshold
    // crossing or subject change. Only the explicit switch locks the view.
    internal void ObserveSection(CharacterId? follow,bool suspended=false)
    {
        if (ship==null || Drive || !autoSection) { observed=null; return; }
        if (suspended) return;
        CharacterId? subject=follow ?? (selected.Length==1 ? selected[0] : null);
        if (subject!=null)
            foreach(var rider in ship.Roster)
                if (rider.Id==subject)
                {
                    // A trip to the guns uses the same steps. Only reveal
                    // the hold for a stop at the entrance or a trip inside.
                    var area=Zone.Outside;
                    if (!rider.Crossing)
                    {
                        if (Hold.Interior(rider.Local)) area=Zone.Inside;
                        else if (Hold.Landing(rider.Local,ship.Links) &&
                            (Hold.Interior(rider.Goal) || Hold.Landing(rider.Goal,ship.Links)))
                            area=Zone.Landing;
                    }
                    // Keep the exit on deck for that walk only. A new
                    // order back through the same hatch is a fresh approach.
                    Vector3? exit=null;
                    if (area==Zone.Landing && observed is { } old && old.Id==rider.Id &&
                        (old.Area==Zone.Inside || old.ExitGoal==rider.Goal ||
                         old.ExitGoal is { } last && Hold.SternLanding(rider.Local) && rider.Goal.Z<=last.Z))
                        exit=rider.Goal;
                    var next=(rider.Id,area,follow.HasValue,exit);
                    if (observed!=next) Section(area==Zone.Inside || area==Zone.Landing && exit==null);
                    observed=next;
                    return;
                }
        observed=null;
    }

    static readonly Meitou.Simulation.Carriers.CarrierId[] HideTop=[Deck.Id],HideHold=[Hold.Id];
    void Section(bool lower)
    {
        if (Cutaway==lower) return;
        Cutaway=lower;
        resetFloor=true;
        camera.Section(lower);
    }
    bool expanded,blocked,inputBlocked,aiming,screenOpen,paused,editing;
    public bool Manual {get; private set;}
    int? world;
    Vector2? pending;
    bool launchHint;
    // Resolve navigation intent before ray casting. A click while parked
    // must never become a delayed waypoint after the next launch.
    bool NeedsLaunch(ShipView? state)
    {
        if (state is not {Parked:true}) return false;
        pending=null;
        aiming=false;
        launchHint=true;
        return true;
    }
    string speed="",metres="30";

    enum Page { Flight, DeckOps, View, Systems, Energy }
    string? observedPlant,focusPlant;
    internal void ObservePlant(string? id)
    {
        if (inputBlocked || id==observedPlant) return;
        observedPlant=id;
        if (id!=null && ship?.Energy.Motors.Any(m=>m?.Site==id)==true) OpenPlant(id);
    }
    void OpenPlant(string? id)
    {
        focusPlant=id;
        selector=Selector.None;
        expanded=true;
        aiming=false;
        Open(Page.Energy);
    }
    Page page=Page.DeckOps;
    bool confirmRescue,invalidHeight;
    string? held;
    double repeatIn;
    static bool Repeats(string? cmd)=>cmd is "Throttle 10" or "Throttle -10" or "Turn -15" or "Turn 15";
    internal void Repeat(double dt,bool down)
    {
        if (!down || blocked || screenOpen || paused || !expanded || ship==null) { held=null; return; }
        if (held==null || (repeatIn-=dt)>0) return;
        // Sustained wheel input at about 10 degrees/s. Avoid a burst on a slow frame.
        repeatIn=.30;
        Act(held switch { "Turn 15"=>"Turn 3","Turn -15"=>"Turn -3",_=>held });
    }

    void SetManual(bool value)
    {
        if (Manual==value) return;
        Manual=value;
        if (ship!=null) enqueue(new DirectControl(value){Tick=tick()});
    }

    void SetDrive(bool enabled)
    {
        Drive=enabled;
        if (enabled) { observed=null; resumeHold=false; Section(false); }
        held=null;
        if (enabled) camera.Enter();
        page=enabled ? Page.Flight : Page.DeckOps;
        selector=Selector.None;
        SetManual(false);
        expanded=aiming=confirmRescue=invalidHeight=false;
        pending=null;
    }

    // Meitou queues ghosts in world coordinates. Hold the pose near the
    // ship while the native planner is open, preserving speed and waypoint.
    internal void Planner(bool active,Vector3 focus)
    {
        bool hold=ship!=null && active && (editing ||
            Vector2.DistanceSquared(new(focus.X,focus.Z),new(ship.Position.X,ship.Position.Z))<=1800*1800);
        if (hold==editing) return;
        editing=hold;
        enqueue(new PlacementSession(hold){Tick=tick()});
    }

    public void Update(ModFrame frame,Deck? pose,CharacterId? follow=null,bool dragging=false)
    {
        if (world!=frame.WorldNumber) { resumeHold=launchHint=false; Manual=false; SetDrive(false); Camera=new(); ship=null; editing=false; Cutaway=resetFloor=false; autoSection=true; observed=null; observedPlant=focusPlant=null; world=frame.WorldNumber; }
        Sync(frame.Snapshot,frame.Selected,pose,frame.Paused ? 0 : frame.Seconds);
        LocateShip(pose,renderedEye ?? frame.CameraEye,renderedFocus ?? frame.CameraTarget,follow,dragging && frame.BuildModeActive);
        renderedFocus=renderedEye=null;
        ObserveSection(follow,!ShipInView || frame.BuildModeActive || frame.ModalOpen || frame.PhotoModeActive);
        if (ShipInView && (Cutaway || resetFloor) && frame.ViewedFloor!=0) frame.ViewedFloor=0;
        resetFloor=false;
        frame.HiddenCarriers=ship==null ? [] : Cutaway ? HideTop : HideHold;
        Planner(frame.BuildModeActive,frame.CameraTarget);
        inputBlocked=frame.BuildModeActive || frame.ModalOpen || frame.DialogueOpen || frame.PhotoModeActive;
        blocked=inputBlocked || frame.TextInputFocused;
        screenOpen=frame.OpenScreens.Count!=0 || frame.ContextMenuOpen || !frame.UiVisible;
        if (ship!=null) speed=(ship.Speed<0 ? "-" : "")+frame.SpeedText(MathF.Abs(ship.Speed));
        if (inputBlocked || screenOpen) selector=Selector.None;
        if (blocked || screenOpen) aiming=confirmRescue=false;
        paused=frame.Paused;
        Repeat(frame.Seconds,frame.Held(MouseButton.Left));
        var limits=ship!=null && !frame.PhotoModeActive ? camera.Bounds(frame.CameraTarget) : null;
        if (limits!=null || frame.CameraBounds!=null) frame.CameraBounds=limits;
        if (blocked || screenOpen) pending=null;
        if (ship==null || blocked || screenOpen) wheelRemainder=0;
        if (pending!=null && !ResolvePending(frame.MovePoint))
            frame.Notify("没有可用地面，请重新点选或使用地图。");
        if (launchHint && ship is {Parked:true}) frame.Notify(Helm.LaunchFirst);
        launchHint=false;
    }

    public void Sync(WorldSnapshot snapshot,IReadOnlyList<CharacterId> selection,Deck? pose,double seconds=1.0/60)
    {
        bool connected=ship!=null;
        bool wasParked=ship is {Parked:true};
        bool occupied=ship is {Crew:>0};
        ship=snapshot.Extra<ShipView>();
        if (ship==null || pose==null)
        {
            SetDrive(false);
            if (connected) Camera=new();
            ship=null; Cutaway=ShipInView=resetFloor=resumeHold=false;
        }
        else
        {
            // React once to an accepted launch or completed landing. A
            // rejected command or subsequent manual G must not steal control.
            if (ship.Building && Drive) SetDrive(false);
            else if (connected && wasParked!=ship.Parked && !ship.Building && Drive==ship.Parked)
                SetDrive(!ship.Parked);
            camera.Track(pose.Value,ship.Underway,Drive,seconds,ship.Parked);
            if (connected && !occupied && ship.Crew>0) camera.Centre();
        }
        selected=selection.ToArray();
    }

    internal bool ResolvePending(Func<Vector2,Vector3?> project)
    {
        if (pending is not { } pixel) return false;
        pending=null;
        if (!Drive || blocked || screenOpen) return false;
        if (NeedsLaunch(ship)) return true;
        var hit=project(pixel);
        if (ship is not {Building:false} || hit is not { } t || !float.IsFinite(t.LengthSquared())) return false;
        enqueue(new PilotCommand(ActionKind.Go,CharacterId.None,new(t.X,t.Z)){Tick=tick()});
        return true;
    }

    // Resolve the pressed pixel against the current terrain in the frame
    // callback. Never project a missed ray onto the ground below the ship.
    public bool Press(UiPickContext p)
    {
        if (!Drive || blocked || ship==null || p.Purpose!=UiPickPurpose.Target) return false;
        if (NeedsLaunch(p.Snapshot.Extra<ShipView>())) return true;
        pending=p.Pixel;
        aiming=false;
        return true;
    }

    void Open(Page next)
    {
        page=next;
        held=null;
        confirmRescue=false;
    }

    void CrewOrder(string arg)
    {
        if (ship==null) return;
        var aboard=selected.Where(ship.Riders.Contains).ToArray();
        if (arg is "refuel" or "water" or "deposit")
        {
            foreach(var id in aboard) enqueue(new ServiceOrder(id,arg=="water",arg=="deposit"){Tick=tick()});
            return;
        }
        if (arg=="inspect")
        {
            foreach(var id in aboard)
                foreach(var entry in ship.Roster)
                    if (entry.Id==id) { if (autoSection && !Drive) Section(Hold.Interior(entry.Local)); camera.Inspect(entry.Local); return; }
            return;
        }
        if (arg=="halt")
        {
            if (aboard.Length!=0) enqueue(new StopCommand(aboard){Tick=tick()});
            return;
        }
        int i=0;
        foreach(var id in selected)
        {
            if (arg=="Board")
            {
                if (!ship.Riders.Contains(id)) enqueue(new PilotCommand(ActionKind.Board,id){Tick=tick()});
            }
            else if (ship.Riders.Contains(id))
            {
                if (arg=="Leave") enqueue(new PilotCommand(ActionKind.Leave,id){Tick=tick()});
                else enqueue(new PilotCommand(ActionKind.Walk,id,Preview.Formation(new(0,400),i++)){Tick=tick()});
            }
        }
    }

    float wheelRemainder;

    void Act(string arg)
    {
        if (inputBlocked) return;
        if (arg!="Rescue") confirmRescue=false;
        if (arg is "speeds" or "heights")
        {
            var next=arg=="speeds" ? Selector.Speed : Selector.Height;
            selector=selector==next ? Selector.None : next;
            held=null;
            aiming=invalidHeight=false;
            return;
        }
        if (arg!="set") selector=Selector.None;
        switch (arg)
        {
            case "flight": Open(Page.Flight); return;
            case "deck": Open(Page.DeckOps); return;
            case "view": Open(Page.View); return;
            case "grid": case "energyPanel": case "energy": OpenPlant(null); return;
            case "feed": enqueue(new EnergyOrder(Circuit.Main){Tick=tick()}); return;
            case "aux": enqueue(new EnergyOrder(Circuit.Auxiliary){Tick=tick()}); return;
            case "bank": enqueue(new EnergyOrder(Circuit.Bank){Tick=tick()}); return;
            case string line when line.StartsWith("motor:") || line.StartsWith("valve:"):
                enqueue(new EnergyOrder(line[0]=='m' ? Circuit.Motor : Circuit.Valve,line[6..]){Tick=tick()});
                return;
            case "deposit": CrewOrder(arg); return;
            case "systems": Open(Page.Systems); return;
            case "Board": case "Leave": case "rally": case "halt": case "refuel": case "water": case "inspect": CrewOrder(arg); return;
            case "Rescue":
                if (!confirmRescue) { confirmRescue=true; return; }
                confirmRescue=false;
                break;
            case "set":
                invalidHeight=!float.TryParse(metres,System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture,out float nMetres) || !(nMetres is >=15.5f and <=999) || ship is {Parked:true} && nMetres>Helm.MaxBerth/10;
                if (invalidHeight) return;
                selector=Selector.None;
                enqueue(new PilotCommand(ActionKind.Alt,CharacterId.None,new(nMetres*10,0)){Tick=tick()});
                return;
            case "mode": if (ship is {Building:false}) SetDrive(!Drive); return;
            case "manual": if (Drive) { SetManual(!Manual); aiming=false; pending=null; } return;
            case "aim": if (Drive) aiming=!aiming; return;
            case "focus": camera.Centre(); if (Cutaway) camera.Section(true); return;
            case "camera": camera.Cycle(); return;
            case "autoCam": camera.ToggleAuto(Drive); return;
            case "free": camera.Select(DeckCamera.Lens.Free); return;
            case "followCam": camera.Select(DeckCamera.Lens.Follow); return;
            case "tail": camera.Select(DeckCamera.Lens.Tail); return;
            case "section": resumeHold=false; Section(!Cutaway); return;
            case "autoSection": autoSection=!autoSection; observed=null; return;
            case "layer": if (Cutaway) Section(false); else camera.NextLayer(); return;
            case "lock": camera.ToggleHeight(); return;
            case "more": expanded=!expanded; held=null; return;
            case "helm": if (ship is {Building:false}) { SetDrive(true); expanded=true; } return;
        }
        var parts=arg.Split(' ');
        if (!Enum.TryParse<ActionKind>(parts[0],out var action)) return;
        if (action is ActionKind.Stop or ActionKind.Land or ActionKind.Build) { aiming=false; pending=null; }
        int n=parts.Length==2 ? int.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (action==ActionKind.Turn && ship is {Speed:<0}) n=-n;
        enqueue(new PilotCommand(action,CharacterId.None,new(n,0)){Tick=tick()});
    }

    internal Func<Meitou.Game.Host.ClientSession?>? ReadSession {get;init;}

    Vector3? renderedFocus,renderedEye;
    public void ModifyCamera(ref CameraModifierContext c)
    {
        renderedFocus=renderedEye=null;
        var pan=DeckCamera.ReleasePan();
        if (c.IsCinemaActive || c.IsPhotoModeActive || c.IsFreeCamera) return;
        // GameLoop.MoveCamera runs before ModFrame delivery. The pose
        // cached in Sync belongs to the previous rendered frame.
        var session=ship!=null ? ReadSession?.Invoke() : null;
        if (session!=null)
        {
            if (world!=(int)session.Epoch ||
                Preview.DrawPose(session.PreviousSnapshot,session.CurrentSnapshot,session.SimulationAlpha) is not { } now) return;
            camera.DrawAt(now);
        }
        ApplyView(c.Camera,c.DeltaTime,pan);
        if (session!=null)
        {
            renderedFocus=c.Camera.Target;
            renderedEye=c.Camera.Eye;
            camera.MatchPan(session.Camera.Strategy);
        }
    }

    internal void ApplyView(Meitou.Game.Rendering.Frame.WorldCamera view,double seconds=1.0/60,Vector2 pan=default)
    {
        if (ship!=null) camera.Apply(view,seconds,Manual,paused,pan);
    }
    public void OnPhotoModeChanged(bool active) { }

    bool KeyDown(UiKeyInput input)
    {
        if (blocked || input.Alt || input.OpenScreens.Count!=0) return false;
        if (input.Key==Key.G)
        {
            if (ship==null) return false;
            Act(input.Ctrl ? "focus" : input.Shift ? "section" : "mode");
            return true;
        }
        if (input.Key==Key.Escape && selector!=Selector.None)
        {
            selector=Selector.None;
            return true;
        }
        if (input.Key==Key.Escape && !aiming && expanded)
        {
            expanded=confirmRescue=false;
            held=null;
            return true;
        }
        if (!Drive || ship==null || input.Ctrl || input.Shift) return false;
        if (input.Key==Key.Escape)
        {
            if (aiming) aiming=false;
            else SetDrive(false);
            return true;
        }
        if (!Manual) return false;
        var cmd=input.Key switch {
            Key.W=>"Throttle 10",Key.S=>"Throttle -10",
            Key.A=>"Turn -15",Key.D=>"Turn 15",
            Key.Q=>"Rise -50",Key.E=>"Rise 50",Key.X=>"Stop",
            _=>null
        };
        if (cmd==null) return false;
        Act(cmd);
        return true;
    }

    public void Register(UiRegistration r)
    {
        r.AddKeyInput(KeyDown);
        r.AddMapInput(input=>
        {
            if (!Drive || input.Typing || input.Kind!=UiMapInputKind.Press || input.Button!=MouseButton.Right ||
                input.View==null || !input.View.Shows(input.Point) || input.Snapshot.Extra<ShipView>() is not {Building:false}) return false;
            pending=null; aiming=false;
            if (NeedsLaunch(input.Snapshot.Extra<ShipView>())) return true;
            input.Enqueue(new PilotCommand(ActionKind.Go,CharacterId.None,input.View.ScreenToWorld(input.Point)){Tick=input.Tick});
            return true;
        });
        r.AddMapMarkers(map=>Markers(map.Snapshot.Extra<ShipView>()));
        r.AddBuildingActions(c=>
        {
            if (!c.Building.Owned || !c.Snapshot.Buildings.Any(x=>x.Id==c.Building.SiteId && x.Complete && !x.Destroyed))
                return [];
            if (c.Building.Record==ShipTown.Engine && c.Building.SiteId is { } engine &&
                ship?.Energy.Motors.Any(m=>m?.Site==engine)==true)
                return [new UiBuildingAction("全船能源","查看供电与四路燃料分配",()=>OpenPlant(engine))];
            if (c.Building.Record is ShipTown.Hull && ship is {Building:false} &&
                c.Snapshot.Buildings.Any(x=>x.Id==c.Building.SiteId && x.Carrier==Deck.Id &&
                    x.Record==ShipTown.Hull))
                return [new UiBuildingAction(Drive ? "交还队伍" : "驾驶飞艇","切换操控与跟随镜头",()=>Act("mode"))];
            return [];
        });
        var action=r.RegisterAction("command",a=>
        {
            if (a.Kind==UiEventKind.Wheel)
            {
                if (a.Argument!="heights" || ship==null || blocked || screenOpen || !float.IsFinite(a.Wheel)) return;
                wheelRemainder+=Math.Clamp(a.Wheel,-200,200);
                int steps=(int)wheelRemainder;
                wheelRemainder-=steps;
                if (steps!=0) enqueue(new PilotCommand(ActionKind.Rise,CharacterId.None,new(steps*50,0)){Tick=tick()});
                return;
            }
            if (Repeats(a.Argument))
            {
                held=null;
                if (a.Kind==UiEventKind.Press && !inputBlocked)
                {
                    held=a.Argument;
                    repeatIn=.42;
                    Act(held);
                }
                return;
            }
            if (a.Argument=="pick")
            {
                if (aiming && Drive && !blocked && !screenOpen && a.Button is MouseButton.Left or MouseButton.Right)
                { if (!NeedsLaunch(ship)) pending=a.Position; aiming=false; }
                return;
            }
            if (a.Argument=="height")
            {
                if (a.Kind is UiEventKind.Text or UiEventKind.Submit) { metres=a.Text; invalidHeight=false; }
                if (a.Kind==UiEventKind.Submit) Act("set");
            }
            else Act(a.Argument);
        });
        var panel=r.RegisterStyle("plate",new UiStyle {Background=new(.064f,.074f,.078f,.95f),
            Text=new(1,.9f,.7f,1), TextAlign="Center"});
        var button=r.RegisterStyle("brass",new UiStyle {Background=new(.19f,.105f,.048f,.44f),
            Text=new(1,.95f,.81f,1), Hover=new(.48f,.37f,.21f,1), Active=new(.15f,.38f,.36f,1),TextAlign="Center"});
        RegisterMeters(r);
        var clear=r.RegisterStyle("targeting",new UiStyle {Background=Vector4.Zero,Text=Vector4.Zero});
        r.Contribute(UiSlots.Overlay,f=>
        {
            float top=DashboardHeight(f.Viewport.Width)+6;
            return new UiNode(r.Key("surface"),UiNodeKind.Panel) {
                Visible=Drive && aiming && !blocked && !screenOpen,
                Placement=new(UiLength.Fill,new(-top-150,1),new(0),new(top)),
                Style=clear,Pickable=true,Pointer=UiPointerEvents.Buttons,Action=action,Argument="pick"
            };
        });
        r.Contribute(UiSlots.Overlay,f=>Layout(r.Key("bridge"),panel,button,action,f.Viewport.Width));
    }

    static IEnumerable<UiMapMarker> Markers(ShipView? s)
    {
        if (s==null) yield break;
        yield return new(new(s.Position.X,s.Position.Z),"Outpost",new(.4f,1,.86f,1),"浮空基地","Sky Fortress");
        if (s.Goal is { } g) yield return new(new(g.X,g.Z),"Movement",new(1,.72f,.2f,1),"航点","Destination");
    }

}
