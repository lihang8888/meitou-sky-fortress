"""Industrial interior for Sky Fortress. Local decimetres, Y up, +Z bow."""
from math import tau, sin, cos
from sky_hardware import (IRON, RUST, TRIM, DARK, PLATE, LIGHT, BRASS, STRIPE,
    SILVER, RUBBER, GLASS, IVORY, RED, JADE, WOOD, parts, beam, box, cyl,
    angled_box, tiled, uv)
from build_flat_deck_model import build_multimat_mesh_bytes


def save(folder, name):
    # Each OGRE submesh uses 16 bit indices. Keep the original atlas slot
    # even if a dense material has to be distributed over several batches.
    batches = []
    for m, faces in parts.items():
        tris = list(tiled(faces))
        for i in range(0, len(tris), 21000):
            batches.append((f'{m}_{i}'.encode(), b'FBSkyFoundry', tris[i:i+21000]))
    def atlas(key, *args):
        return uv(key.split(b'_')[0], *args)
    (folder/(name+'.mesh')).write_bytes(build_multimat_mesh_bytes(batches, uv_mapper=atlas))
    parts.clear()


def pipe(m, radius, *points):
    for a, b in zip(points, points[1:]):
        cyl(m, a, b, radius, 8 if radius >= 1.5 else 6)
    for p in points[1:-1]:
        box(TRIM if m != TRIM else IRON, *p, *([radius*2.14]*3))


def loom(a, b, sag, width=.9, m=RUBBER):
    v = a
    for i in range(1, 6):
        u = i/5
        x,y,z = (j+(k-j)*u for j,k in zip(a,b))
        point = x, y-4*u*(1-u)*sag, z
        beam(m, v, point, width)
        v = point


def wheel(x,y,z,r=4):
    # Facing the service aisle (-Z).
    cyl(BRASS,(x,y,z-1),(x,y,z+4),r*.22)
    for i in range(10):
        def p(j):
            return x+cos(j*tau/10)*r,y+sin(j*tau/10)*r,z
        beam(RED,p(i),p(i+1),.75)
        if not i%2:
            beam(TRIM,(x,y,z),p(i),.49)


def dial(x,y,z,r=2.4,angle=.6):
    for m,d,k in [(BRASS,0,1),(IVORY,-.5,.8)]:
        cyl(m,(x,y,z+d),(x,y,z+d-1),r*k,12)
    beam(DARK,(x,y,z-1.57),(x+r*.67*cos(angle),y+r*.67*sin(angle),z-1.57),.27)


def span(folder):
    # 20 m of open bar grating over a utility trench. No opaque sheet under
    # the tread. The bundled cables, clamps and steam mains can be seen through it.
    for i in range(-8,9):
        box(PLATE if i%4 else TRIM,i*2.5,-.56,0,.63,1.12,200)
    for z in range(-99,100,4):
        box(IRON,0,-1.1,z,44,.54,.46)
    for s in (-1,1):
        x=22*s
        box(DARK,x,-2.8,0,1.3,4.8,200)
        for y in [-.4,-5.2]:
            box(TRIM,x,y,0,4,.8,200)
        for z in range(-90,100,40):
            box(STRIPE,x,.045,z,3,.13,12)
            box(IRON,x,-17,z,2,24,2)
            beam(RUST,(x,-19,z),(x,-5,z+20),1.3)
            box(PLATE,x,-29,z,5,2,5)
            box(DARK,x,-.1,z+12,3.7,.45,3)
            box(LIGHT,x,.22,z+12,2.8,.3,1.4)
    for z in range(-80,101,40):
        box(DARK,0,-3,z-1,46,2.3,1.9)
        box(RUST,0,-23,z-1,44,2.5,3)
    for x,y,r,m in [(-14,-14,4.4,JADE),(-4.5,-15,3.2,RUST),(3,-11,1.9,BRASS),(8,-12,1.6,SILVER)]:
        cyl(m,(x,y,-100),(x,y,100),r)
        for z in range(-82,101,40):
            cyl(TRIM if x<0 else IRON,(x,y,z),(x,y,z+2),r+.82)
    for z in [-90,-46,0,46,90]:
        box(IRON,15,-13,z,10,1.4,2)
    for i in range(4):
        for z in range(-100,100,50):
            loom((11+i*2,-10,z),(11+i*2,-10,z+50),4+i*.83,1.47,RUBBER if i!=1 else TRIM)
    save(folder,'PipeBridge')

    # Descending stair, high landing at the origin, bottom 6 m along +Z.
    for j in range(16):
        z=3.75*(j+.5)
        y=-30*(j+.5)/16
        box(IRON,0,y-.55,z,32,1.1,3.8)
        box(STRIPE if j%5==0 else PLATE,0,y,z+1.3,31,.35,.68)
        for s in [-1,1]:
            box(DARK,s*12,y,z,1.3,.22,1.3)
    for s in [-1,1]:
        x=15.8*s
        beam(RUST,(x,-2,0),(x,-32,60),2,3)
        for z in (0,20,40,60):
            box(IRON,x,4-z/2,z,1.2,14,1.3)
        for y in (5,11):
            beam(BRASS if y==11 else TRIM,(x,y,0),(x,y-30,60),1.1)
    save(folder,'PitStair')


def rail(x,z,dx,dz):
    n=max(1,round((abs(dx)+abs(dz))/29))
    for y,m,d in [(-17,IRON,1.9),(-13,TRIM,.65),(-7.6,BRASS,1)]:
        beam(m,(x,y,z),(x+dx,y,z+dz),d)
    for j in range(n+1):
        a,b=x+dx*j/n,z+dz*j/n
        box(RUST,a,-12.7,b,1.15,11,1.15)
        box(PLATE,a,-17,b,2,2,2)
        if j%3==0:
            box(STRIPE,a,-10,b,1.36,3,1.36)


def rails(folder):
    for s in [-1,1]:
        for start,end,step in [(-345,-85,-295),(-45,135,-20),(175,375,215)]:
            rail(s*24,start,0,step-16-start)
            rail(s*24,step+16,0,end-step-16)
            rail(s*246,start,0,end-start)
            for z in [start,end]:
                rail(s*24,z,s*222,0)
        for z in [-385,415]:
            rail(s*24,z,s*190,0)
            rail(s*246,z,s*46,0)
        for lo,hi in [(-385,-82),(-48,415)]:
            rail(s*293,lo,0,hi-lo)
    for z in (-385,415):
        rail(-24,z,48,0)
    save(folder,'GalleryRail')


def partition(folder):
    # Side section of riveted transverse bulkhead. The central and outer
    # walks pass between these walls. Low kickplates remain on the camera side.
    for z in (-2,2):
        box(DARK,0,6,z,216,12,2)
        box(TRIM,0,12,z,218,1,2.5)
    for x in range(-104,105,26):
        box(RUST,x,6,0,2,12,7)
    save(folder,'Sill')
    for i in range(4):
        x=-81+54*i
        box(JADE if i==0 else IRON,x,20,0,53.8,16,2)
        for d in (-1,1):
            beam(TRIM,(x-26*d,13,0),(x+26*d,27,0),1.6,3)
        box(DARK,x,24,0,25,6,4)
        for j in [-1,1]:
            box(LIGHT if i%2 else GLASS,x+7*j,24,0,11,3,5)
    for x in range(-108,109,54):
        box(RUST,x,20,0,4,18,6)
        box(STRIPE,x,17,0,4.4,6,6.2)
    box(PLATE,0,28,0,222,2,6)
    for d in [-1,1]:
        for y in (16,20):
            loom((-108,y+6,d*3),(-54,y+4,d*4),6,.85)
        cyl(BRASS,(-108,14,d*4),(108,14,d*4),1.25)
    save(folder,'Baffle')


def cradle(folder):
    # 16 x 11.3 metre bay around a removable 8 x 7.6 metre machine.
    # Frame, instrumentation, cable trays and supply risers stay when empty.
    box(DARK,0,1,56,158,2,30)
    for x in (-76,-43,43,76):
        for z in (-32,35,68):
            if abs(x)==43 and z==35: continue
            box(IRON,x,26,z,2.5,52,5)
            for d in [-1,1]:
                box(TRIM,x,26,z+d*2.5,4,53,.7)
            box(PLATE,x,2,z,7,4,9)
            box(STRIPE,x,10,z,4,7,6)
            box(RUST,x,49,z,5,4,8)
    for y in (5,27,48):
        box(TRIM,0,y,68,154,3,3)
        if y>5: box(PLATE,0,y+1.5,68,156,.66,5)
    for x in (-57,-19,19,57):
        for left in (-1,1):
            beam(IRON,(x-18*left,6,68),(x+18*left,46,68),2)
        # Breaker boxes, porcelain switches and fuses in the rear rack.
        box(JADE,x,35,62,27,16,8)
        box(PLATE,x,35,57.8,24,13,.65)
        for j in (-8,-4,0,4,8):
            box(RUBBER,x+j,36,57,2,7,1)
            box(LIGHT if j==-8 else RED,x+j,39,56,1.9,1.4,1.2)
            cyl(IVORY,(x+j,43,62),(x+j,48,62),1.2,6)
            loom((x+j,47,62),(x+j,43,49),3+j*.18,.8)
    for y,m in [(11,RUST),(18,JADE),(24,BRASS)]:
        pipe(m,2.65,(-76,y,49),(76,y,49))
        for x in (-69,-26,26,69):
            cyl(PLATE,(x-1,y,49),(x+1,y,49),3.4)
    for s in [-1,1]:
        x=s*60
        box(DARK,x,1,1,36,2,76)
        for y in (3,47):
            box(TRIM,x,y,-32,34,3,4)
            box(IRON,s*76,y,0,4,3,70)
            box(PLATE,s*76,y,0,5,.68,72)
        for k in [-1,1]:
            beam(RUST,(s*76,6,32*k),(s*76,46,-32*k),2)
        # Feed trunk behind the machine, with a loose return into the skid.
        pipe(IRON,4,(s*69,4,43),(s*69,49,43),(s*69,49,-19),(s*69,34,-19))
        for i in range(4):
            loom((s*(74-i*2),48,-29),(s*(44+i*4),47,41),10+i*2,1.1,TRIM if i==1 else RUBBER)
        box(RUST,x,12,-31,25,19,9)
        box(PLATE,x,13,-36,23,14,1)
        for j in (-6,0,6):
            dial(x+j,16,-36.6,2.35,j*.21+1.1)
            box(DARK,x+j,10,-37,4,3,.75)
            box(RED if j else LIGHT,x+j,11,-37.8,2,1,1)
        for j in (-1,1):
            pipe(BRASS,1.2,(x+j*7,3,-26),(x+j*7,25,-26),(x+j*7,25,-31))
            wheel(x+j*7,25,-35,3.5)
        box(IRON,x,46,-35,20,4,5)
        box(LIGHT,x,45,-38,16,2,1)
    save(folder,'ServiceRack')


def storage(folder):
    # Banks of oil-cooled cells, bus bars, insulators and sagging jumpers.
    for side in (-1,1):
        for j in range(3):
            for i in range(2):
                x,z=side*(52+13*i),-14+j*20
                cyl(JADE,(x,4,z),(x,37,z),6,10)
                for y in (6,20,35):
                    cyl(PLATE,(x,y,z),(x,y+1.3,z),6.6,10)
                cyl(BRASS,(x,37,z),(x,43,z),1.45)
                for y in (38,40,42): cyl(IVORY,(x,y,z),(x,y+.83,z),2.6)
            box(BRASS,side*58.5,43,z,17,1.2,2)
            loom((side*52,43,z),(side*27,40,z-4),9,1.65,RUBBER)
        box(BRASS,side*65,43,6,2,1.3,44)
        box(TRIM,side*46,23,0,2,43,3)
        for j in range(6):
            box(IRON,side*56,8+j*4.7,35,25,1.6,5)
    # Quick-disconnect copper blades behind the centre.
    for x in range(-32,33,16):
        for z in (42,51):
            cyl(IVORY,(x,9,z),(x,36,z),4,8)
            for y in range(15,35,5):
                cyl(TRIM,(x,y,z),(x,y+.9,z),4.6)
        beam(BRASS,(x,37,42),(x,42,55),2.7)
    save(folder,'CellVault')


def engines(folder):
    # Each turbine has its own manifold behind its bearings. Four frames
    # can sit side by side without sharing a foundation or a fuel inlet.
    for s in [-1,1]:
        x=s*18
        cyl(IRON,(x,23,31),(x,23,61),15,16)
        for z in range(33,62,5):
            cyl(PLATE if z%2 else RUST,(x,23,z),(x,23,z+1.7),16,16)
        pipe(TRIM,5.7,(x,44,22),(x,48,22),(x,48,52),(x,35,52))
        for z in (29,46): cyl(SILVER,(x,48,z),(x,48,z+2),6.6,12)
        for j in (-1,1):
            pipe(BRASS,1.3,(x+7*j,37,-4),(x+7*j,42,-4),(x+7*j,42,42),(x+7*j,33,42))
        for y in (15,23,31):
            pipe(RUST,2.1,(x,y,60),(x,y,67),(s*42,y,67))
    save(folder,'ExhaustBank')
    for x in [-42,42]:
        for z in (-32,37,68):
            box(TRIM,x,26,z,3,52,4)
            box(IRON,x,4,z,5,8,6)
            box(STRIPE,x,11,z,3.3,6,4.4)
        beam(IRON,(x,3,36),(x,48,67),2)
        for y in (7,47):
            box(PLATE,x,y,17,4,2,101)
        for i in range(3):
            loom((x,47,61),(x,42,-26),9+i*3,1,RUBBER if i!=1 else BRASS)
        box(DARK,x,46,-32,4,4,9)
        box(LIGHT,x,46,-37,3,2,1)
    for z in (-32,35,69):
        box(RUST,0,50,z,85,2,2)
        box(IRON,0,51,z,86,1,4)
    box(DARK,0,14,62,80,28,19)
    for j in range(12):
        x=j*6-33
        box(JADE,x,26,68,4,34,7)
        box(BRASS,x,44,68,4,3,3)
    for x in (-34,34):
        box(JADE,x,18,-34,12,20,8)
        dial(x,23,-38,3.5)
        wheel(x,13,-40,4)
    save(folder,'EngineFrame')
    # Shared condenser tower at the outboard end.
    for i in range(3):
        z=i*32-26
        cyl(IRON,(0,1,z),(0,43,z),13,14)
        for y in range(6,44,5):
            cyl(TRIM if i%2 else JADE,(0,y,z),(0,y+2,z),14,14)
        cyl(PLATE,(0,43,z),(0,47,z),10,12)
        pipe(BRASS,2,(0,47,z),(-6,50,z),(-6,50,z+19),(-6,29,z+19))
    box(RUST,0,3,10,33,6,100)
    for x in [-13,13]:
        box(IRON,x,28,-38,3,52,3)
        box(IRON,x,28,59,3,52,3)
        for y in [10,30,51]:
            box(PLATE,x,y,10,2,2,98)
    for z in (-10,22):
        for y in (12,20):
            cyl(TRIM,(-17,y,z),(17,y,z),3)
    save(folder,'Condenser')


def reservoir(folder):
    # Open cistern. The four baffles extend through the moving water surface.
    box(DARK,0,1,0,157,2,71)
    for s in [-1,1]:
        box(JADE,0,15,s*35,156,29,2)
        box(TRIM,0,29,s*35,161,2,4)
        box(IRON,s*78,15,0,3,29,72)
        box(PLATE,s*78,29,0,4,2,72)
        for x in range(-72,73,18):
            box(RUST,x,15,s*36,3,29,4)
            beam(PLATE,(x,4,s*38),(x,20,s*36),3)
        for i in range(1,7):
            box(IVORY,s*78-s*2,4*i,0,1,1,5 if i%2 else 10)
    for x in (-48,-16,16,48):
        box(IRON,x,14,0,2,26,67)
        box(PLATE,x,27,0,3,2,70)
    for x in (-65,65):
        pipe(JADE,3,(x,13,-54),(x,34,-54),(x,34,-21),(x,25,-21))
        cyl(PLATE,(x,34,-44),(x,34,-41),4.1)
        wheel(x,30,-57)
    save(folder,'Reservoir')
    box(GLASS,0,0,0,153,.55,67)
    save(folder,'Waterline')

    # Oily black surface, with short, broken reflections along the baffles.
    box(RUBBER,0,0,0,153,.6,67)
    for i,x in enumerate((-70,-42,-11,21,55)):
        for j in range(3):
            box(DARK if j!=1 else IRON,x+j*2,.34,-27+(13*i)%26+j*1.6,6+j*3,.07,.42)
    save(folder,'OilLine')

    # Twin cradle rack spanning the rear lip. Its feet land on the existing
    # baffles, well clear of the crosswalk. Leave the foreground open.
    box(RUBBER,0,2.2,0,153,.25,67)
    for z in (-36,36):
        box(STRIPE,0,28,z,148,3,2.6)
    for x in (-48,16,48):
        for z in (9,32):
            box(IRON,x,43,z,2,32,2)
            box(TRIM,x,29,z,5,3,5)
    for y in (30,45):
        for z in (11,30):
            box(PLATE,0,y,z,144,2,2)
        for x in (-70,-48,-32,0,16,48,70):
            box(RUST,x,y,20,2,2,24)
        for i,x in enumerate((-61,-39,-23,-7,8,26,41,60)):
            if y==45 and i in (1,5): continue
            m=(RED,IRON,TRIM,RUST)[(i+y)%4]
            cyl(m,(x,y+7.5,10),(x,y+7.5,31),6.4,16)
            for z in (10,16,25,31):
                cyl(DARK,(x,y+7.5,z-.6),(x,y+7.5,z+.6),6.8,16)
            for sign,z in [(-1,9),(1,32)]:
                cyl(m,(x,y+7.5,z-sign*.65),(x,y+7.5,z),5.9,16)
                cyl(BRASS,(x+2,y+10,z),(x+2,y+10,z+sign),1.1)
            cyl(STRIPE if i%3 else IVORY,(x,y+7.5,19),(x,y+7.5,22),6.55,16)
    for x in (-48,16):
        beam(RUST,(x,30,33),(x+32,58,33),1.6)
        beam(IRON,(x,58,34),(x+32,30,34),1.6)
    for x in (-48,48):
        pipe(TRIM,1.6,(x,29,-2),(x,58,-2),(x,58,9))
        cyl(PLATE,(x,38,-2),(x,41,-2),2.7)
        loom((x,57,9),(x-12,51,9),6,1)
    pipe(RED,1.6,(-48,58,-2),(48,58,-2))
    save(folder,'DrumRack')


def station(folder):
    # At the pit lip, neutral Y is the high walk. Controls face aft.
    for x in (-9,9):
        box(IRON,x,-10,0,2,38,3)
        box(STRIPE,x,4,-2,2.3,7,2)
        beam(TRIM,(x,-22,0),(x,-7,8),1.6)
        pipe(BRASS,1.45,(x,-28,6),(x,8,6),(x,8,0))
    box(RUST,0,8,0,22,10,6)
    box(JADE,0,12,-2,25,9,4)
    box(PLATE,0,12,-4,22,7,.8)
    for i in (-6,0,6):
        dial(i,12,-4.6,2.3,.9+i*.23)
        box(RUBBER,i,6,-4,4,3,2)
        box(LIGHT if i==0 else RED,i,6,-5,3,1,1)
    box(IRON,0,17,0,26,1,10)
    box(STRIPE,0,17,-5,23,1,1)
    wheel(0,7,6,4)
    save(folder,'GalleryDesk')
    # Duct plate and a feed from the console to each service pad.
    for x in (-6,6):
        pipe(RUST if x>0 else JADE,1.6,(x,2,1),(x,1,4),(x,1,30))
    for j in range(9):
        box(PLATE,0,2,j*3.5+1,20,.7,2.6)
    for x in [-10,10]:
        box(TRIM,x,1,15,1,2.5,31)
    save(folder,'Conduit')
    # Stowage and service risers recessed along the inboard wall.
    for k in range(3):
        z=28*k-28
        box(IRON,0,14,z,15,27,24)
        box(WOOD if k==1 else JADE,0,15,z,16,23,22)
        for y in (5,23):
            box(TRIM,0,y,z,17,1.5,23)
        for x in (-8,8):
            for i in range(5):
                box(DARK,x,13+i*1.6,z,1,.65,15)
            box(IVORY,x,9,z,1,3,11)
        if k==1:
            cyl(RUST,(0,28,z),(0,41,z),8,12)
            cyl(IRON,(0,41,z),(0,43,z),8.5,12)
            wheel(0,37,z-10,4)
        else:
            for x in (-4,4):
                pipe(BRASS,2,(x,28,z),(x,36,z),(x,36,z+8),(x,5,z+8))
    save(folder,'Lockers')


def water(folder):
    for s in (-1,1):
        x=s*58
        # Cylindrical sediment filters and the surge vessel.
        for z,r,m in [(-9,11,IRON),(19,14,JADE)]:
            cyl(m,(x,4,z),(x,39,z),r,16)
            cyl(PLATE,(x,39,z),(x,42,z),r*.77,14)
            for y in [7,23,36]:
                cyl(TRIM,(x,y,z),(x,y+1.5,z),r+1,16)
            pipe(BRASS,2,(x,42,z),(x,46,z),(s*32,46,z),(s*32,29,z))
        box(GLASS,x,23,-20,3.4,23,1)
        for i in range(6):
            box(IVORY,x+2,13+i*4,-20.7,2,.65,.6)
        pipe(JADE,3,(x,5,32),(x,14,46),(s*22,14,46),(s*22,14,28))
        cyl(IRON,(s*20,17,44),(s*20,17,62),10,12)
        for z in [45,48,51,54,57]:
            cyl(SILVER,(s*20,17,z),(s*20,17,z+1),11,12)
    save(folder,'FilterPlant')


def services(folder):
    # Each pit has its own feed. Pipes turn into the wall and terminate
    # underneath the gallery. Fittings stay out of the operator aisle.
    for x in (-60,60):
        for i,m in enumerate((JADE,BRASS,RUST)):
            z=40+i*8
            a=1 if x>0 else -1
            pipe(m,2.1,(x,8,z),(x,16+i*6,z),(x+a*14,16+i*6,z),(x+a*14,4,z))
    for x in (-26,0,26):
        box(RUBBER,x,1,-50,22,.8,14)
        for j in range(5):
            box(PLATE,x-8+j*4,1.44,-50,.47,.2,13)
    save(folder,'PitFeed')


def end_works(folder):
    # Spaces behind the end stairs are not walkable. Use the full depth for
    # the main intake headers, expansion joints and cable drums.
    for z,m in [(-13,JADE),(9,RUST)]:
        cyl(m,(-204,14,z),(204,14,z),9.5,14)
        for x in range(-195,196,39):
            cyl(IRON,(x-2,14,z),(x+2,14,z),11.4,14)
            box(TRIM,x,4,z,5,8,24)
    for i in range(-3,4):
        x=i*57
        box(IRON,x,6,0,5,12,50)
        for z in (-23,23):
            box(TRIM,x,18,z,4,35,3)
        box(IRON,x,34,0,5,3,48)
        cyl(PLATE,(x,20,0),(x,32,0),8,12)
        cyl(RUST,(x,30,0),(x,34,0),9,12)
        wheel(x,31,-11,6)
    for z in (-22,22):
        box(IRON,0,35,z,402,2,3)
        for x in range(-171,171,57):
            loom((x,32,z),(x+57,32,z),6,.9)
    for i in range(4):
        cyl(BRASS if i%2 else TRIM,(-208,27,8+i*4),(208,27,8+i*4),1.6)
    save(folder,'Header')

    # Inboard post on a gallery edge. Lamp faces the centre of the walk.
    box(IRON,0,12,0,1.5,24,2)
    box(STRIPE,0,5,0,1.9,7,2.4)
    box(RUST,0,16,0,4,6,5)
    pipe(RUBBER,.6,(0,14,0),(0,22,0),(-6,22,0))
    box(TRIM,-4,23,0,10,1.5,3)
    beam(IRON,(0,17,0),(-5,22,0),.9)
    box(DARK,-7,22,0,6,2,9)
    box(LIGHT,-7,20,0,5,2.5,7)
    for z in (-3,0,3): box(TRIM,-7,20,z,5.6,2.8,.36)
    save(folder,'CageLight')
    box(LIGHT,0,0,0,.28,.28,1.65)
    box(IVORY,0,0,.76,.31,.31,.42)
    save(folder,'Spark')


def suction(folder):
    # Unit hose sections have a narrow brass ferrule, the foot remains rigid.
    cyl(RUBBER,(0,0,0),(0,1,0),1,12)
    cyl(TRIM,(0,0,0),(0,.055,0),1.14,12)
    save(folder,'FBSkyHose')
    cyl(IRON,(0,-6,0),(0,1,0),3.6,14)
    for i in range(10):
        a=tau*i/10
        box(BRASS,4*cos(a),-3,4*sin(a),.75,6,.75)
    for y,m in [(-7,STRIPE),(-2,TRIM),(0,RUST)]:
        cyl(m,(0,y,0),(0,y+1,0),4.7,14)
    cyl(PLATE,(0,1,0),(0,3,0),3,12)
    save(folder,'FBSkyStrainer')


def terrace(folder):
    # One saddle per envelope, reversed for port. Leave both rotor bays clear.
    for z in range(-180,181,20):
        box(PLATE,690,98,z,100,4,19.96)
        box(TRIM,740,100,z,2,2,20)
    for z in range(-180,181,60):
        box(IRON,690,93,z,104,6,5)
        for x in (650,730):
            box(RUST,x,82,z,5,20,5)
            beam(IRON,(x,76,z),(690,93,z),4)
    for j in range(20):
        x,y=532.75+5.5*j,16+4.2*(j+1)
        box(IRON,x,y-2.4,0,5.55,4.8,36)
        box(STRIPE if j%4==0 else TRIM,x-2,y,0,1,.45,36)
    for s in (-1,1):
        beam(RUST,(530,11,s*17),(640,95,s*17),4)
        beam(TRIM,(530,28,s*18),(640,112,s*18),1.4)
        for j in range(6):
            box(IRON,530+22*j,21+16.8*j,s*18,1.5,15,1.5)
        for x in range(640,741,20):
            box(RUST,x,106,s*190,2,13,2)
        box(TRIM,690,112,s*190,102,1.6,1.6)
    for z in range(-190,191,19):
        box(IRON,740,106,z,1.6,13,1.6)
    box(TRIM,740,112,0,1.6,1.6,380)
    save(folder,'FBSkyTerrace')


def generate(folder):
    terrace(folder)
    suction(folder)
    span(folder)
    rails(folder)
    partition(folder)
    cradle(folder)
    storage(folder)
    engines(folder)
    water(folder)
    services(folder)
    reservoir(folder)
    station(folder)
    end_works(folder)
