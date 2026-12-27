// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Game.Rendering.Objects;
using Meitou.Game.Host;
using Meitou.Game.Rendering.Overlays;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using SkyFortressLab;

static class WalkPointerChecks
{
    const BindingFlags Any=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static void Check(bool ok,string why)
    {
        if (!ok) throw new Exception(why);
    }

    // Exercise the actual client picker with a simple two-sided leaf and
    // the ship's own published door. The synthetic ray runs through its centre.
    static void DoorMask(World w,BuildSite house)
    {
        var snapshot=w.Snapshot;
        var door=snapshot.DoorPicks.First(d=>d.Building==house.Id);
        var session=RuntimeHelpers.GetUninitializedObject(typeof(WorldSession));
        typeof(WorldSession).GetProperty("World",Any)!.SetValue(session,w);
        var type=DeckPlacement.Player.FieldType;
        var ui=RuntimeHelpers.GetUninitializedObject(type);
        DeckPlacement.Session.SetValue(ui,session);
        var use=type.GetProperty("Furniture",Any)!.GetValue(ui)!;
        var picking=DeckPlacement.Picking.GetValue(ui)!;
        picking.GetType().GetProperty("GroundHidden",Any)!.SetValue(picking,true);
        var at=door.Origin+door.Slide*snapshot.Doors.GetValueOrDefault((door.Building,door.Door)).Open;
        var rotation=door.Rotation ?? Quaternion.CreateFromAxisAngle(Vector3.UnitY,door.Yaw);
        var eye=at+Vector3.Transform(Vector3.UnitZ*30,rotation);
        type.GetField("Width",Any)!.SetValue(ui,100);
        type.GetField("Height",Any)!.SetValue(ui,100);
        type.GetField("ViewProjection",Any)!.SetValue(ui,Matrix4x4.CreateLookAt(eye,at,Vector3.UnitY)*
            Matrix4x4.CreateOrthographic(20,20,1,100));
        Func<string,int,IReadOnlyList<(Vector3[],int[])>> shape=(_,_)=>[
            ([new(-5,-5,0),new(5,-5,0),new(0,5,0)],[0,1,2,2,1,0])];
        use.GetType().GetProperty("DoorShape",Any)!.SetValue(use,shape);
        var hidden=new HashSet<string>();
        use.GetType().GetProperty("CarrierSiteHidden",Any)!.SetValue(use,(Func<string,bool>)hidden.Contains);
        var pick=use.GetType().GetMethod("PickDoorAt",Any)!;
        bool Hit()=>pick.Invoke(use,[new Vector2(50,50)])!=null;
        Check(Hit(),"visible door missed");
        hidden.Add(house.Id);
        Check(!Hit(),"invisible deck door intercepted hold walk");
        hidden.Clear();
        Check(Hit() && snapshot.DoorPicks.Contains(door),"restored door missed");
        Console.WriteLine("PASS native door pick on deck, skipped in hold, restored on deck");
    }

    // Exercise the 0.49.1 mask and marker code with data objects only.
    // No game loop, window, graphics device or input.
    internal static PilotCommand Run(World w,GameInstall install,GameDatabase db,BuildSite house,Deck deck,CharacterId id)
    {
        DoorMask(w,house);
        var scene=(WorldObjectRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldObjectRenderer));
        scene.InteriorView=new Dictionary<string,int>();
        scene.HiddenCarrierSites=new HashSet<string>();
        var field=typeof(WorldObjectRenderer).GetField("_streamer",Any)!;
        var streamer=RuntimeHelpers.GetUninitializedObject(field.FieldType);
        field.SetValue(scene,streamer);
        var zones=field.FieldType.GetField("_zones",Any)!;
        var table=(IDictionary)Activator.CreateInstance(zones.FieldType)!;
        zones.SetValue(streamer,table);
        var zone=Activator.CreateInstance(zones.FieldType.GenericTypeArguments[1])!;
        table.Add(WorldLayout.ZoneOf(house.Position.X,house.Position.Z),zone);
        var rooms=zone.GetType().GetField("Interiors",Any)!;
        var shapes=new InteriorCollisions(install);
        InteriorVolume Room(string key,Vector3 at)=>InteriorVolume.For(db,db.Find(house.Record)!,key,at,house.Rotation,shapes)!;
        var own=Room(house.Id,house.Position);
        rooms.SetValue(zone,new[]{own});

        var ui=RuntimeHelpers.GetUninitializedObject(DeckPlacement.Player.FieldType);
        var picking=DeckPlacement.Picking.GetValue(ui)!;
        void Set(object o,string key,object value)=>o.GetType().GetProperty(key,Any)!.SetValue(o,value);
        Set(picking,"GroundHidden",true);
        Set(picking,"ClosedBuildingHit",(Func<Vector3,Vector3,float,bool,bool,float?>)scene.ClosedBuildingHit);
        var hidden=ui.GetType().GetMethod("Obscured",Any)!.CreateDelegate<Func<(Vector3,Vector3),float,bool,bool>>(ui);
        var marker=(MarkerRenderer)RuntimeHelpers.GetUninitializedObject(typeof(MarkerRenderer));
        Set(ui,"Markers",marker);
        Set(ui,"MovementMarker",true);
        var pointer=new WalkPointer(Console.WriteLine);
        var constructor=typeof(ModFrame).GetConstructors(Any).Single();
        var host=RuntimeHelpers.GetUninitializedObject(constructor.GetParameters()[0].ParameterType);
        host.GetType().GetField("Player",Any)!.SetValue(host,ui);
        pointer.Update((ModFrame)constructor.Invoke([host]),deck);
        var buildings=ui.GetType().GetProperty("BuildingSelection",Any)!.GetValue(ui)!;
        var selected=buildings.GetType().GetField("Selected",Any)!;
        var site=RuntimeHelpers.GetUninitializedObject(selected.FieldType);
        Set(site,"SiteId","turbine");
        selected.SetValue(buildings,site);
        Check(pointer.SelectedSite=="turbine","native engine selection");
        selected.SetValue(buildings,null);
        Check(pointer.SelectedSite==null,"stale engine selection");
        Console.WriteLine("PASS native Meitou building selection and release");
        Set(ui,"Follow",id);
        Check(pointer.Followed==id,"Meitou player follow target");
        ui.GetType().GetProperty("Follow",Any)!.SetValue(ui,null);
        Check(pointer.Followed==null,"stale native follow");
        Console.WriteLine("PASS read and release native Meitou camera follow target");
        var goal=deck.ToWorld(new(373,32.47f,-357));
        var origin=goal+Vector3.UnitY*550;
        bool Blocked(float t)=>hidden((origin,-Vector3.UnitY),t,false);
        List<SimCommand> commands=[];
        var press=new UiPickContext(default,origin,-Vector3.UnitY,UiPickPurpose.Target,[id],false,
            w.Snapshot,Blocked,w.Tick,commands.Add);
        Check(Blocked(550) && Preview.Press(press) && commands.Count==0,"expected an empty house to obscure normal picks");
        Check(Preview.Press(press,0,scene.InteriorView,pointer) && commands.Single() is PilotCommand {CabinY:>30} order &&
            Vector3.Distance(deck.ToWorld(order.Destination),goal)<1,"closed room swallowed the walk");
        Check(marker.Strength==1 && !marker.Attack && Vector3.Distance(marker.At,goal)<1,"native walk marker missing");
        var moved=new Deck(deck.Position+new Vector3(10,20,30),Quaternion.Identity);
        pointer.Follow(moved);
        Check(Vector3.Distance(marker.At,moved.ToWorld(new(373,32.47f,-357)))<1,"marker lost carrier");
        marker.At=Vector3.One;
        pointer.Follow(deck);
        Check(marker.At==Vector3.One,"overwrote newer marker");
        marker.Strength=0;
        commands.Clear();
        rooms.SetValue(zone,new[]{own,Room("other",house.Position+Vector3.UnitY*260)});
        Check(Preview.Press(press,0,scene.InteriorView,pointer) && commands.Count==0 && marker.Strength==0,"walk through second house");
        rooms.SetValue(zone,new[]{own});
        var eye=goal+Vector3.Transform(new Vector3(-240,500,120),deck.Rotation);
        var direction=Vector3.Normalize(goal-eye);
        var angled=new UiPickContext(default,eye,direction,UiPickPurpose.Target,[id],false,w.Snapshot,
            t=>hidden((eye,direction),t,false),w.Tick,commands.Add);
        Check(Preview.Press(angled,0,scene.InteriorView,pointer) && commands.Single() is PilotCommand walk &&
            Vector3.Distance(deck.ToWorld(walk.Destination),goal)<1 && Vector3.Distance(marker.At,goal)<1,"angled closed room");
        commands.Clear();
        marker.Strength=0;
        var shownHit=typeof(WorldObjectRenderer).GetMethod("ShownInteriorHit",Any)!
            .CreateDelegate<Func<Vector3,Vector3,float,float?>>(scene);
        Set(picking,"ShownInteriorHit",shownHit);
        var visible=new Dictionary<string,int>();
        scene.InteriorView=visible;
        var roofs=typeof(WorldObjectRenderer).GetMethod("LoadedInteriors",Any)!
            .CreateDelegate<Func<IEnumerable<InteriorVolume>>>(scene);
        Check(roofs().Any(r=>r.PlacementId==house.Id),"visible roof missing");
        scene.HiddenCarrierSites=new HashSet<string>{house.Id};
        Check(!roofs().Any(r=>r.PlacementId==house.Id),"garland left on hidden roof");
        Console.WriteLine("PASS holiday garland excludes hidden carrier roof");
        var ship=w.Snapshot.Extra<ShipView>()!;
        PilotCommand? gallery=null;
        foreach(float dx in new[]{0f,220f})
        {
            var lower=deck.ToWorld(new(270,Hold.GalleryY,-281));
            var top=lower+Vector3.Transform(new Vector3(dx,550,0),deck.Rotation);
            var ray=Vector3.Normalize(lower-top);
            bool Mask(float t)=>hidden((top,ray),t,false);
            var pick=new UiPickContext(default,top,ray,UiPickPurpose.Target,[id],false,w.Snapshot,Mask,w.Tick,commands.Add);
            scene.HiddenCarrierSites=new HashSet<string>();
            visible[house.Id]=0;
            float distance=Vector3.Distance(top,lower);
            Check(shownHit(top,ray,distance)!=null && Mask(distance),"expected deck house above gallery "+dx);
            Check(!CabinDrawing.PassageBlocked(pick,distance,ship.Houses) && Mask(distance),
                "open passage exemption leaked into regular clicks");
            // Keep the very same geometry and change only the owner.
            // This exercises ShownInteriorHit rather than a closed mask.
            rooms.SetValue(zone,new[]{Room("other",house.Position)});
            visible["other"]=0;
            Check(Mask(distance) && CabinDrawing.PassageBlocked(pick,distance,ship.Houses),
                "bypassed another shown building at hatch");
            visible.Remove("other");
            rooms.SetValue(zone,new[]{own});
            Check(Preview.Press(pick,0,visible,pointer,true) && commands.Count==0,"unexpected walk through shown room");
            scene.HiddenCarrierSites=new HashSet<string>{house.Id};
            CabinDrawing.Show(ship,0,visible,true);
            Check(!Mask(distance) && visible.ContainsKey(house.Id) && Preview.Press(pick,0,visible,pointer,true) &&
                commands.Single() is PilotCommand {CabinY:Hold.GalleryY} orderBelow &&
                Vector3.Distance(deck.ToWorld(orderBelow.Destination),lower)<1 &&
                marker.Strength==1 && Vector3.Distance(marker.At,lower)<1,"blocked lower walk "+dx);
            gallery=(PilotCommand)commands.Single();
            commands.Clear();
            marker.Strength=0;
        }
        scene.HiddenCarrierSites=new HashSet<string>();
        visible.Clear();
        Console.WriteLine("PASS native vertical and angled walk picks below hidden starboard house");
        Set(ui,"MovementMarker",false);
        Check(Preview.Press(press,0,scene.InteriorView,pointer) && commands.Count==1 && marker.Strength==0,"ignored marker option");
        w.Commands.Enqueue(commands.Single());
        Console.WriteLine("PASS closed house mask, intervening building, native move marker, following and marker option");
        return gallery!;
    }
}
