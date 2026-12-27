"""Shop-built boarding bridge, wind arm hardware and stern connections."""
import csv
from pathlib import Path
from sky_hardware import (IRON, RUST, TRIM, DARK, PLATE, LIGHT, BRASS, STRIPE,
                          SILVER, GRILLE, IVORY, RED, WOOD, JADE, cyl, beam,
                          box, sin, cos, tau, finish, parts)
from build_sky_hull_mesh import (lower_gallery_meshes, build_col_xml,
    rect_prism_grid_tris, emit_quad, verify_closed_manifold, build_multimat_mesh_bytes, guns)


def pin(x,y,z,r,half):
    cyl(IRON,(x,y,z-half),(x,y,z+half),r,12)
    for side in (-1,1):
        def at(d): return (x,y,z+side*(half+d))
        cyl(TRIM,at(0),at(1.7),r*1.14,12)
        cyl(BRASS,at(1.7),at(2.3),r*.54,6)


def landing():
    # Origin on the upper snap node, z=-584. The first riser is
    # outboard of the hull lip at -648, the last touches z=-738.
    box(GRILLE,0,-1.3,-36,40,2.5,56)
    for i in range(16):
        z=-64-(i+.5)*90/16
        box(PLATE,0,-3-i*4,z,40,2.1,6.6)
        box(BRASS,0,-1.83-i*4,z-2.6,40,.35,.86)
    for side in (-1,1):
        x=side*20
        for a,b in [((x,0,-9),(x,0,-64)),((x,0,-64),(x,-64,-154))]:
            for h,m,r in [(-2.5,IRON,4),(7,TRIM,1),(14,RUST,1.9)]:
                beam(m,(x,a[1]+h,a[2]),(x,b[1]+h,b[2]),r)
        for z,y in [(-10,0),(-37,0),(-64,0),(-86.5,-16),(-109,-32),(-131.5,-48),(-154,-64)]:
            box(IRON,x,y+6,z,2.6,17,2.6)
            box(STRIPE,x,y+2,z,3.2,5,3.2)
        box(LIGHT,x,15,-10,2.7,2,2.7)
    box(STRIPE,0,.14,-10,38,.3,4)


def sponson(x,z,y,d):
    # Downward bevel keeps the sight line below the gun clear.
    tris=[]
    def section(u):
        return [(x+u,y,z),(x+u,y,z+d*56),(x+u,y-5,z+d*48),(x+u,y-5,z)]
    left,right=section(-28),section(28)
    for i,n in enumerate(((0,1,0),(0,0,d),(0,-1,0),(0,0,-d))):
        j=(i+1)%4
        emit_quad(tris,left[i],right[i],right[j],left[j],n)
    for side in (-1,1):
        emit_quad(tris,*section(side*28),(side,0,0))
    verify_closed_manifold(tris,95)
    return tris


def armour():
    # Same centres and sizes as the projectile tests in DeckArmour. Mirrored
    # offsets use the root of each gun walkway, never the gun's bearing.
    layout=Path(__file__).resolve().parents[1]/'meitou'/'SkyFortressLab'/'Armour.csv'
    metals=dict(IRON=IRON,JADE=JADE,RUST=RUST,DARK=DARK,PLATE=PLATE)
    with layout.open(encoding='utf-8-sig',newline='') as stream:
        rows=csv.reader(stream)
        next(rows)
        for group,part,metal,*dims in rows:
            x,y,z,w,h,length=map(float,dims)
            for u in ((-x,x) if x else (0,)):
                if group=='stern':
                    box(metals[metal],u,y,z,w,h,length)
                else:
                    assert group=='pod'
                    for _,old,root,_,d in guns.DECKS:
                        box(metals[metal],(230 if old>0 else -230)+u,y,root+d*z,w,h,length)

    # Bolted seams over the armour belt. Keep both 40-unit doorways and
    # every stair bay clear of braces, walk obstacles and tall silhouettes.
    for i in range(-8,9):
        x=i*44
        box(TRIM,x,-18,-644.65,2.6,59,1.5)
        box(PLATE if i%3 else JADE,x,-3,-645.6,6,9,.8)
        for y in (-42,-24,6):
            cyl(BRASS,(x,y,-645.3),(x,y,-646.1),.78,6)
    for s in (-1,1):
        box(STRIPE,s*390,-16,-644.5,39,4,1.4)
        box(DARK,s*390,-11,-645,14,4,2)
        box(LIGHT,s*390,-11,-646.1,10,1.4,.5)
        for z,top in [(-651,12),(-680,0),(-713,-12),(-747,-24),(-790,-34)]:
            box(TRIM,s*420.5,(top-48)/2,z,2,48+top,4)
            box(BRASS,s*421.7,top-3,z,.8,3,5)
        beam(PLATE,(s*422,12,-644),(s*422,-34,-764),3,4)
        for x in (42,116,188,274,336,395):
            box(RUST if x%3 else JADE,s*x,-41,-807.8,21,11,1)
            box(STRIPE,s*x,-39,-808.45,13,2.4,.6)


def mantlet(cx,y,z,d):
    # Backed viewing slit, rolled brow and two scallops for normal mounts.
    def at(t): return z+d*t
    box(DARK,cx,y+14.4,at(50.15),13,3,.5)
    box(TRIM,cx,y+16.7,at(50.5),15,1.3,2)
    box(BRASS,cx,y+14.5,at(50.5),.85,2.4,.4)
    box(STRIPE,cx,y+4,at(50.25),14,3,.65)
    for s in (-1,1):
        box(TRIM,cx+s*13,y+10,at(49),10,1.1,2.6)
        box(PLATE,cx+s*22.5,y+8,at(50.4),7,13,.9)
        beam(IRON,(cx+s*26,y+16,at(44)),(cx+s*22,y+16,at(49)),1.5)
        for h in (3,13):
            cyl(BRASS,(cx+s*22.5,y+h,at(50)),(cx+s*22.5,y+h,at(51.6)),.64,6)


def platforms():
    armour()
    for _,old,z,y,d in guns.DECKS:
        outer=1 if old>0 else -1
        cx=outer*230
        # Walkway centre and brass shoe marking the single remote post.
        for u in (-9,9):
            box(TRIM,cx+u,y+.13,z+d*20,1,.24,38)
        for u in (-13,13):
            box(STRIPE,cx+u,y+.12,z+d*51,9,.24,3)
        for side in (-1,1):
            x=cx+side*26
            # Overlapping cheek plates with a sloped entry.
            for i,h in enumerate((8,14,16)):
                p=z+d*(9+14*i)
                box(JADE if i%2==0 else RUST,x,y+h/2,p,2.5,h,14)
                box(IRON,x+side*1.55,y+h*.53,p,.8,h*.64,12)
                for t in (-4,4):
                    for a in (2,h-2):
                        cyl(BRASS,(x,y+a,p+t),(x+side*2.6,y+a,p+t),.57,6)
                box(STRIPE if not i else TRIM,x,y+h,p,3.3,1.2,14)
                box(IRON,x,y+h/2,z+d*(2+14*i),3,h+1,2)
            box(IRON,x,y+8,z+d*44,3,17,3)
            box(RED if side==outer else LIGHT,x,y+17,z+d*44,2.8,2,2.8)
            # Narrow recoil braces stay beneath the side armour.
            beam(IRON,(x,y-14,z-3*d),(x,y-4,z+27*d),3.5)
            box(IRON,x,y-8,z-3*d,5,16,5)
        mantlet(cx,y,z,d)
    # Four trusses tie into the keel below the lower slab (bottom -58).
    for x in (-375,-125,125,375):
        beam(IRON,(x,-40,-602),(x,-66,-660),10,9)
        beam(IRON,(x,-65,-650),(x,-65,-786),11,12)
        beam(RUST,(x,-84,-580),(x,-89,-700),8,7)
        beam(RUST,(x,-89,-700),(x,-68,-786),8,7)
        for i in range(4):
            p=-638-30*i
            beam(TRIM,(x,-65,p),(x,-85,p-18),4)
            box(IRON,x,-63,p-20,15,10,9)
        box(STRIPE,x,-67,-657,17,13,9)


def bridge():
    # The only permanent platform starts at the physical deck end z=600.
    box(GRILLE,0,-1,-40,40,2,80)
    for i in range(10):
        box(PLATE if i%3 else WOOD,0,.08,-76+i*8,37,.35,7.55)
    for s in (-1,1):
        x=s*22
        box(IRON,x,-5,-40,6,12,82)
        for i in range(5):
            z=-79+19*i
            box(RUST,x,6,z,3,15,3)
            box(TRIM,x,13,z,4,1.8,4)
            box(STRIPE,x,-3,z,7,8,5)
            if i<4:
                beam(PLATE,(x,13,z),(x,13,z+19),1.8)
                beam(DARK,(x,7,z),(x,7,z+19),1.1)
        beam(IRON,(x,-8,-5),(x,-36,-45),5)
        beam(TRIM,(x,-9,-27),(x,-36,-45),3.5)
        cyl(IRON,(s*18,0,0),(s*27,0,0),5.2,16)
        cyl(BRASS,(s*27,0,0),(s*28,0,0),3.2,8)
        box(LIGHT,x,15,-3,3,3,3)
    box(STRIPE,0,.34,-2,39,.45,3)


def section():
    # Fixed-length stage. Tread spacing and UV density never change.
    box(GRILLE,0,-.9,-35,34,1.5,70)
    for i in range(12):
        z=-(i+.5)*70/12
        box(PLATE if i%4 else WOOD,0,-.08,z,33,.65,5.4)
        box(BRASS,0,.33,z+2.25,33,.26,.68)
    for s in (-1,1):
        box(IRON,s*17,-.6,-35,1.8,2.8,70)
        for z in (-7,-63):
            box(STRIPE,s*17,.6,z,2.1,1,9)


def shoe():
    box(IRON,0,-1.1,4,38,2,16)
    for i in range(5):
        box(STRIPE if i==4 else GRILLE,0,0,i*3-2,38,.7,2.9)
    for s in (-1,1):
        box(RUST,s*18,-1,5,3,3.4,18)
        cyl(BRASS,(s*16,0,0),(s*20,0,0),2.25,10)


def socket():
    # Outrigger mounted to the two metal saddles around each gas bag.
    box(IRON,-52,0,0,122,23,29)
    for dz in (-14,14):
        beam(IRON,(-110,-40,dz),(-22,-5,dz),7,8)
        beam(TRIM,(-77,-44,dz),(-62,-6,dz),5)
        box(GRILLE,-34,0,dz,61,16,2)
        cyl(TRIM,(-75,7,dz),(-6,7,dz),2.2)
    for x in (-70,-29,-3):
        box(RUST,x,0,0,7,27,34)
        pin(x,0,0,3.6,17)
    box(STRIPE,6,0,0,7,28,35)


def slide():
    box(PLATE,-97,0,0,194,14,21)
    for z in (-10,10):
        for y in (-6,6):
            cyl(SILVER,(-190,y,z),(0,y,z),2.1)
        box(DARK,-96,0,z,182,3,1)
        for j in range(12):
            box(BRASS,-10-j*14,0,z*1.1,3,2.5,.7)
    box(STRIPE,-14,0,0,12,17,25)
    pin(0,0,0,11.1,18)
    # Both cylinder bearings ride on this crosshead at y=40.
    box(IRON,-48,-8,0,17,8,27)
    for z in (-10,10):
        beam(RUST,(-55,-7,z),(-48,-16,z),5,5)
        beam(IRON,(-40,-7,z),(-48,-16,z),5,5)
    pin(-48,-16,0,3.3,21)


def spar():
    for s in (-1,1):
        for q in (-1,1):
            beam(IRON,(s*10,2,q*9),(s*6,142,q*6),3)
        for i in range(6):
            y=6+i*22
            a=10-i*.6
            b=a-.6
            d=(-1)**i
            beam(TRIM,(d*a,y,s*a),(-d*b,y+22,s*b),2.1)
            beam(PLATE,(s*a,y,-d*a),(s*b,y+22,d*b),2.1)
        cyl(TRIM,(s*5,6,0),(s*5,138,0),1.3)
    for i in range(7):
        size=23-1.18*i
        box(RUST if i%2 else IRON,0,6+i*22,0,size,3,size)
    box(STRIPE,0,10,0,22,5,22)
    pin(0,63,0,4.6,15)
    pin(0,144,0,9,12)
    box(IRON,0,139,0,19,13,17)
    box(RED,0,155,0,4,4,4)


def jack():
    cyl(RUST,(0,0,0),(0,66,0),3.5,12)
    for y in (4,48,62):
        cyl(IRON,(0,y,0),(0,y+4,0),4.25,12)
    cyl(TRIM,(3.4,4,0),(3.4,60,0),.85)
    pin(0,0,0,5.1,6)


def piston():
    cyl(SILVER,(0,-63,0),(0,0,0),2.55,12)
    pin(0,0,0,4.4,6)


def outfit(folder):
    for name,fn in [('SternSteps',landing),('FBSkyGuards',platforms),('FBSkyApron',bridge),
                    ('FBSkyRunner',section),('FBSkyShoe',shoe),('FBSkySocket',socket),
                    ('FBSkySlide',slide),('FBSkySpar',spar),('FBSkyJack',jack),('FBSkyPiston',piston)]:
        fn()
        finish(folder,name)
    box('top',0,1,-8,42,3,18)
    (folder/'SternSteps_COL.xml').write_bytes(build_col_xml('SternSteps_COL.xml',[('Top',parts.pop('top'))]))
    lower_gallery_meshes(fixed_stairs=False, bow_steps=False)
    pods=[(name,sponson(230 if x>0 else -230,z,y,d)) for name,x,z,y,d in guns.DECKS]
    for _,faces in pods:
        parts['LowerGallery'].extend(faces)
    for key,mat in [('LowerGallery','FBSkyGrateIron'),('LowerAccent','FBSkyPaint'),('LowerCopper','FBSkyCopperMach')]:
        data=build_multimat_mesh_bytes([(key.encode(),mat.encode(),parts.pop(key),1/16)])
        (folder/('FBSky'+key+'.mesh')).write_bytes(data)
    # The legacy ship's baked collision included both permanent ramps.
    deck=rect_prism_grid_tris(list(range(-420,421,60)),[-810,-755,-700,-646],-58,-48)
    filename='FBSkyLowerGallery_COL.xml'
    (folder/filename).write_bytes(build_col_xml(filename,[('LowerGallery_Deck',deck),
        *pods]))
    from sky_hold import generate
    generate(folder)
