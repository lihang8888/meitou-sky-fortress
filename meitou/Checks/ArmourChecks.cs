// SPDX-License-Identifier: GPL-3.0-or-later
using System.Numerics;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using SkyFortressLab;

static class ArmourChecks
{
    internal static void Run(World world,CombatSystem combat,Deck ship)
    {
        static void Check(bool expected,string why)
        {
            if (!expected) throw new Exception("armour: "+why);
        }

        foreach(float yaw in new[]{0f,.75f,-1.8f,MathF.PI})
        {
            var deck=new Deck(new(-78530,566,114565),Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw));
            string? Ray(Vector3 from,Vector3 to,Access links=Access.None,float max=1)
            {
                DeckArmour.First(deck,links,deck.ToWorld(from),deck.ToWorld(to)-deck.ToWorld(from),max,out var plate);
                return plate;
            }
            for(int x=-418;x<=418;x+=11)
            for(int y=-46;y<15;y+=4)
            {
                Check(Ray(new(x,y,-700),new(x,y,-580))!=null,$"transom hole {x}/{y}");
                Check(Ray(new(x,-100,-690),new(x,-20,-690))=="gallery","underfloor");
            }
            Check(Ray(new(0,-200,0),new(0,30,0))=="liner","hull liner");
            Check(Ray(new(0,0,0),new(0,35,0))=="deck","ceiling of hold");
            Check(Ray(new(525,-100,0),new(525,30,0))=="rim","rim");
            Check(Ray(new(110,-100,616),new(110,30,616))==null,"open bow recess");
            var cells=new int[Deck.Rows];
            cells[7]=1<<6;
            var skin=DeckArmour.Skin(cells);
            float Through(float x)=>DeckArmour.First(deck,Access.None,deck.ToWorld(new(x,0,0)),
                Vector3.UnitY*35,1,out _,skin);
            Check(Through(0)<0 && Through(50)>=0 && Through(-50)>=0,"grate and solid neighbours");
            Check(Ray(new(0,-10,-710),new(0,-10,-600),max:.25f)==null,"earlier native obstruction");
            Check(Ray(new(0,50,-710),new(0,50,-600))==null,"open air");
            Check(Ray(new(0,-10,-643),new(0,-10,-642))=="header","short shot in plate");
            foreach(int s in new[]{-1,1})
            {
                Check(Ray(new(s*500,-26,-688),new(s*360,-26,-688))=="web","lateral plate");
                Check(Ray(new(s*390,-35,-680),new(s*390,-35,-585))=="hatch","sealed hatch");
                Check(Ray(new(s*390,-35,-680),new(s*390,-35,-585),Hold.Flag(Hold.Door,s))==null,"open passage");
                foreach(int dir in new[]{-1,1})
                {
                    Vector3 P(float x,float y,float outward)=>new(230*s+x,-48+y,(dir>0?638:-810)+dir*outward);
                    Check(Ray(P(0,-600,37),P(0,13,37))=="shoe","through operator feet");
                    Check(Ray(P(0,9,37),P(50,-1,37))=="flank","through side plating");
                    Check(Ray(P(0,17,37),P(50,17,37))==null,"above side plating");
                    Check(Ray(P(0,14,80),P(0,14,32))=="visor","front shield");
                    Check(Ray(P(22,13,32),P(22,13,80))=="cheek","outgoing cheek");
                    Check(Ray(P(-13,6,80),P(-13,6,31))=="apron","low shot");
                    foreach(int x in new[]{-13,13})
                    {
                        Check(Ray(P(x,13,31),P(x,13,80))==null,"standard embrasure");
                        Check(Ray(P(x,0,54),P(x,-700,54))==null,"vertical shot");
                        Check(Ray(P(x,8,54),P(x,-110,1300))==null,"forward shot");
                    }
                    foreach(int angle in Enumerable.Range(0,36))
                    {
                        float a=angle*MathF.Tau/36;
                        Check(Ray(P(0,-38,40),P(1200*MathF.Cos(a),-50,40+1200*MathF.Sin(a)))==null,
                            "wing lower hemisphere");
                    }
                }
            }
        }
        Console.WriteLine("PASS armoured stern, open and sealed hatches, four mantlets, eight standard mounts and lower hemisphere at four headings");

        // Exercise the actual patched line query on a moving ship. This is
        // also the query ProjectileFlight.Step calls before testing bodies.
        var method=AccessTools.Method(typeof(CombatSystem),"ShotHit");
        Vector3 outside=ship.ToWorld(new(0,-10,-710)),inside=ship.ToWorld(new(0,-10,-600));
        foreach(bool flight in new[]{false,true})
        {
            object[] args=[world,outside,inside-outside,flight ? 5f : 20f,false,false,flight];
            var hit=(float)method.Invoke(combat,args)!;
            Check(MathF.Abs(hit-.6f)<.001f && (bool)args[4],$"ShotHit flight={flight} t={hit} wall={args[4]}");
        }
        Console.WriteLine("PASS native aiming and projectile collision both stop at the moving transom");
    }
}
