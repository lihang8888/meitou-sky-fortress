"""Meitou-only refit. Coordinates in decimetres, Y up, bow at +Z."""
from sky_hardware import (IRON, RUST, TRIM, DARK, PLATE, LIGHT, BRASS, STRIPE,
    SILVER, GRILLE, RUBBER, GLASS, IVORY, RED, JADE, parts, beam, box, cyl, finish,
    angled_box, sin, cos, tau, split)
import build_sky_hull_mesh as hull
from build_flat_deck_model import build_col_xml, build_multimat_mesh_bytes


def clip(faces, bounds):
    # Cut just the enclosed solid out of each panel. Preserve the normals
    # and world-projected UVs of the original side armour and envelope.
    for a,b,c,n in faces:
        poly=[a,b,c]
        if any(all(p[i]<lo for p in poly) or all(p[i]>hi for p in poly)
               for i,(lo,hi) in enumerate(bounds)):
            yield a,b,c,n
            continue
        for i,(lo,hi) in enumerate(bounds):
            for edge,side in [(lo,0),(hi,1)]:
                if len(poly)<3: break
                if all(p[i]==edge for p in poly): continue
                halves=split(poly,i,edge)
                piece,poly=halves[side],halves[1-side]
                for k in range(2,len(piece)):
                    yield piece[0],piece[k-1],piece[k],n


def skin(folder):
    hull.hull()
    hull.sack(-1)
    hull.sack(1)
    hull.wasteland_details()
    cuts=[((-520,520),(11,13),(-600,600)),((-272,272),(-54,35),(600,651))]
    for s in [-1,1]:
        cuts.extend([(sorted((s*196,s*284)),(-61,14),(530,601)),
                     (sorted((s*499,s*551)),(-54,40),(-89,89)),
                     (sorted((s*366,s*414)),(-54,-15),(-670,-590))])
    for key,material in [(hull.H,'SkyFortressRustHull'),(hull.I,'SkyFortressRustIron'),
                         (hull.R,'FBSkyPaint'),(hull.SH,'FBSkyCopperMach')]:
        faces=parts.pop(key)
        for cut in cuts: faces=list(clip(faces,cut))
        stem=key if key==hull.H else 'FBSky'+key
        (folder/(stem+'.mesh')).write_bytes(build_multimat_mesh_bytes(
            [(key.encode(),material.encode(),faces,1/40)]))
    parts.clear()
    # The intact surface and the interchangeable strips share the same UV
    # phase. All horizontal translations are multiples of the texture repeat.
    def surface(stem):
        (folder/(stem+'.mesh')).write_bytes(build_multimat_mesh_bytes(
            [(b'SkyFortress',b'SkyFortressRustHull',parts.pop('deck'),1/40)]))
    box('deck',0,14,0,1040,4,1200)
    surface('SkyFortress')
    for count in range(1,14):
        box('deck',count*40,14,40,count*80,4,80)
        surface(f'SkyRow{count}')
    for side in (-1,1):
        box('deck',side*525,14,0,10,4,1180)
        box('deck',side*375,14,615,230,4,30)
    box('deck',0,14,615,120,4,30)
    box('deck',0,14,-615,980,4,30)
    surface('SkyRim')
    slab=hull.rect_prism_grid_tris(list(range(-500,501,50)),list(range(-600,601,50)),12,16)
    for name in ['SkyFortress_1000x1200_COL.xml','SkyFortress_COL.xml']:
        (folder/name).write_bytes(build_col_xml(name,[('SkyFortress_Hull',slab)]))
    for s in [-1,1]:
        box(IRON,s*36, -2,0,4,4,64)
        box(TRIM,0,-2,s*30,68,4,4)
        for x in [-30,-10,10,30]: box(STRIPE,x,-.32,s*30,10,.6,2)
    for i in range(-8,9): box(PLATE,i*4,-1.05,0,1,2,56)
    for i in range(-3,4): box(IRON,0,-2.65,i*8,68,1.2,1.4)
    for s in (-1,1):
        box(TRIM,s*36,.32,0,4,.7,64)
        for z in (-26,0,26): box(BRASS,s*36,.76,z,1.8,.4,1.8)
    for key, triangles in parts.items():
        parts[key]=[(*( (x*80/76,y,z*80/64) for x,y,z in face[:3]),face[3]) for face in triangles]
    finish(folder,'Skylight')
    collision(folder,'Skylight',77,1,77)
    box(PLATE,0,-2,0,76,4,64)
    finish(folder,'Blanking')


def stairs():
    # 16 rises at 0.4 m. Keep handrails on the edge of the treads.
    for i in range(16):
        x=3.125+6.25*i
        y=-2-4*i
        box(GRILLE,x,y-1,0,6.4,2,36)
        box(STRIPE,x+2.8,y-.5,0,1,1,36)
        box(RUST,x+3,y-3,0,.8,4,35)
    for s in [-1,1]:
        z=s*18
        beam(IRON,(0,-4,z),(100,-68,z),4)
        for i in range(5):
            box(TRIM,i*25,5-16*i,z,2,18,2)
        for y in (5,13): cyl(BRASS,(0,y,z),(100,y-64,z),.95,8)


def arch(x,y,z):
    for s in [-1,1]:
        box(IRON,x+s*19,y+15,z,4,30,5)
        box(STRIPE,x+s*19,y+8,z,4.5,9,6)
        beam(TRIM,(x+s*19,y+23,z),(x+s*12,y+30,z),3)
    box(RUST,x,y+31,z,42,4,6)
    box(LIGHT,x,y+31,z,10,1.5,7)


def walks(folder):
    stairs()
    finish(folder,'FlightSteps')
    for s in [-1,1]:
        box(GRILLE,s*80,14,620,40,4,40)
        box(IRON,s*80,22,639,40,2,2)
        for x in [62,98]: box(TRIM,s*x,20,639,2,13,2)
        box(GRILLE,s*230,-50,620,60,4,40)
        box(TRIM,s*258,-42,620,2,12,40)
        arch(s*230,-48,599)
        for x in [55,155,285]:
            beam(IRON,(s*x,-61,562),(s*x,-50,633),6)
        box(IRON,s*100,-19,598,200,70,4)
        box(RUST,s*261,-19,598,19,70,4)
        box(IRON,s*230,-5,598,60,34,4)
        box(IRON,s*501,-17,19,4,66,138)
        box(IRON,s*501,-1,-68,4,29,40)
    finish(folder,'BowApron')
    box(GRILLE,0,-2,0,40,4,32)
    box(TRIM,19,6,0,2,14,32)
    box(STRIPE,19,13,0,3,1,32)
    finish(folder,'SideFoot')
    # Back rail only. Leave both the approach from the deck and the
    # first descending tread clear on either side of the hull.
    for x in [-8,8]:
        box(IRON,x,6,14,1.8,12,2)
        box(BRASS,x,1,14,3.4,2,3)
    for y in [5,12]:
        box(TRIM,0,y,14,18,1.5,2)
    for x in [-6,0,6]: box(STRIPE,x,12.8,14,3,.4,2)
    finish(folder,'ServiceHead')
    arch(0,0,0)
    finish(folder,'SternHatch')
    box(DARK,0,15,0,44,30,3)
    for i in range(-2,3): box(RUST,i*8,15,0,6,28,4)
    box(STRIPE,0,16,0,42,4,5)
    finish(folder,'Bulkhead')
    for name,w,h,d in [('ServiceHead',18,13,28),('SternHatch',40,30,6)]:
        collision(folder,name,w,h,d)


def collision(folder,name,w,h,d):
    box('bounds',0,h/2,0,w,h,d)
    filename=name+'_COL.xml'
    (folder/filename).write_bytes(build_col_xml(filename,[('Body',parts.pop('bounds'))]))


def floors(folder):
    # Keep broad surfaces on the original large-scale hull material.
    def slab(x,z,w,d):
        box('slab',x,-49.75,z,w,3.5,d)
    # Only draw the outboard liner through deck grates. It is not a
    # walkable floor and must not silhouette as one in the section view.
    box('liner',0,-59,0,1040,3,1200)
    (folder/'HullLiner.mesh').write_bytes(build_multimat_mesh_bytes(
        [(b'Liner',b'FBSkyGrateIron',parts.pop('liner'),1/22)]))
    box(GRILLE,0,-1.75,0,200,3.5,40)
    for edge in (-19,19):
        box(IRON,0,-2.5,edge,200,6,2)
        for x in range(-90,100,20):
            box(STRIPE,x,.6,edge,10,.6,2.2)
    finish(folder,'SideSpan')
    slab(0,0,600,960)
    for s in [-1,1]:
        slab(s*230,540,50,120)
        slab(s*355,-445,110,70)
        slab(s*390,-542.5,44,125)
    (folder/'HoldFloor.mesh').write_bytes(build_multimat_mesh_bytes(
        [(b'Floor',b'FBSkyGrateIron',parts.pop('slab'),1/22)]))
    for s in [-1,1]:
        # Pump outlets under the two water bays. Overlap both the hull
        # skin at -82 and the moving hose at -90, including on retraction.
        x,z=s*160,-245
        for m,y0,y1,r in [(IRON,-84,-80,11),(RUST,-89,-83,6),
                          (BRASS,-91,-88,5),(DARK,-91.3,-90,3.2)]:
            cyl(m,(x,y0,z),(x,y1,z),r,16)
        for j in range(8):
            a=tau*j/8
            px,pz=x+8.5*cos(a),z+8.5*sin(a)
            cyl(TRIM,(px,-85,pz),(px,-83,pz),.85,6)
        # Peripheral cells look into the frame and the feed pipes below
        # the gun bays, clear of the side stairs and stern doors.
        for x in (330,438,499):
            for a,b in [(-395,-95),(95,568)]:
                box(IRON,s*x,-32,(a+b)/2,5,6,b-a)
        for z in (-390,-310,-230,-150,110,190,270,350,430,510):
            box(RUST,s*411,-35,z,193,4,5)
            beam(TRIM,(s*322,-33,z),(s*493,-33,z+48),2.4)
        for x,m in [(449,BRASS),(462,DARK),(478,TRIM)]:
            for z0,z1 in [(-570,-100),(100,570)]:
                cyl(m,(s*x,-24,z0),(s*x,-24,z1),4,8)
                for z in range(z0+20,z1,76):
                    cyl(IRON,(s*x,-24,z),(s*x,-24,z+3),5.4,8)
    finish(folder,'HullServices')
    for s in [-1,1]:
        for offset,z in [(160,-245),(160,55),(68,55),(160,265)]:
            x=s*offset
            box(DARK,x,-47.6,z,89,.8,84)
            for t in [-1,1]:
                box(TRIM,x+t*43,-47,z,2,1.5,82)
                for i in (-30,0,30): box(STRIPE,x+i,-47,z+t*41,18,1.4,2)
            for i in [-16,16]:
                box(BRASS,x+i,-47.7,z-52,2,.6,12)
        for z in [-400,-306,-160,0,140,320,420]:
            x=s*298
            box(RUST,x,-20,z,6,56,8)
            box(STRIPE,x,-40,z,7,12,9)
            box(LIGHT,x,-13,z,8,4,10)
            beam(TRIM,(x,-7,z),(x-s*20,9,z),3)
        # The aft cross passage runs through x=+/-300 at z=-476..-445.
        # End the wall and its two pipes before the passage opens at -410.
        for z,l in [(-251,314),(218,524)]:
            box(IRON,s*301,-38,z,4,20,l)
            for i in range(2):
                cyl(BRASS if i else JADE,(s*297,-30-7*i,z-l/2),(s*297,-30-7*i,z+l/2),2.4,8)
        for i in range(2):
            cyl(TRIM,(s*297,-30-7*i,-409),(s*297,-30-7*i,-406),3.3,10)
        # Recessed edge marks lead out from each stair foot and around
        # the corner to the hatch. No standing posts in the sight line.
        for z,end in [(-474,374),(-447,406)]:
            for x in range(254,end-18,24):
                box(BRASS,s*x,-47.8,z,16,.4,1.6)
            box(BRASS,s*(end-7),-47.8,z,16,.4,1.6)
            box(BRASS,s*end,-47.8,z-8,2,.4,14)
            for at in range(z-31,-588,-24):
                box(STRIPE,s*end,-47.8,at,2,.4,15)
        for z in [265,55,-245]:
            x=s*160
            beam(TRIM,(x-26,6,z-48),(x+26,6,z-48),3)
            for i in (-1,1): box(IRON,x+22*i,8,z-48,2,8,3)
            box(DARK,x,5,z-48,16,3,8)
            box(LIGHT,x,3,z-48,13,2,5)
        for x in [191,269]:
            box(IRON,s*x,-40,540,4,16,120)
        # Landings and higher connecting plates. Keep the forward and aft
        # approaches at their previous elevation outside the stair flights.
        for z in (414,-384):
            box(PLATE,s*230,-19,z,34,2,4)
        box(IRON,s*296,-19,-65,9,2,34)
        for z in [265,55,-245]:
            box(DARK,s*160,-47.9,z-50,68,.5,17)
            for off in (-23,23):
                box(STRIPE,s*160+off,-47.4,z-60,17,.7,2)
        for z in [535,-462]:
            for k in (-1,1):
                box(BRASS,s*230+k*14,-47.68,z,1.5,.55,26)
        arch(s*390,-48,-604)
        arch(s*230,-48,479)
    # Keep the full width of each walkway open above ankle height.
    for faces in parts.values():
        for a,b,c,_ in faces:
            if max(a[1],b[1],c[1])<=-46: continue
            for s in (-1,1):
                xs=[s*p[0] for p in (a,b,c)]
                zs=[p[2] for p in (a,b,c)]
                if min(xs)<406 and max(xs)>245 and min(zs)<-445 and max(zs)>-476:
                    raise ValueError("Engine room detail blocks the stern cross passage")
    finish(folder,'EngineRoom')


def machinery(folder):
    for name in ['Turbine','Cells','Cistern']:
        box(IRON,0,2,0,80,4,76)
        for s in [-1,1]:
            box(TRIM,37*s,5,0,4,5,72)
            box(STRIPE,30*s,4,-37,14,4,3)
        box(JADE,0,9,-35,26,17,9)
        box(DARK,0,11,-40,24,10,2)
        for i in [-1,0,1]:
            box(GLASS if i else LIGHT,7*i,13,-41,5,4,1)
            cyl(BRASS,(7*i,8,-41),(7*i,8,-43),1.3,10)
        if name=='Turbine':
            for s in [-1,1]:
                x=18*s
                box(RUST,x,10,0,22,14,52)
                cyl(IRON,(x,24,-27),(x,24,29),16,20)
                for z in [-26,-16,8,23]:
                    cyl(TRIM,(x,24,z),(x,24,z+3),17,20)
                cyl(DARK,(x,24,-29),(x,24,-27),14,20)
                for j in range(3):
                    cyl(BRASS,(x-9*s+j*5*s,40,-13),(x-9*s+j*5*s,40,20),1.5,8)
                cyl(RUST,(x,24,22),(x,45,22),6,12)
                cyl(SILVER,(x,44,22),(x,46,22),7,12)
        elif name=='Cells':
            for i in range(4):
                for j in range(3):
                    x,z=i*18-27,j*20-19
                    cyl(JADE,(x,5,z),(x,35,z),8,12)
                    for y in [6,26,34]: cyl(TRIM,(x,y,z),(x,y+2,z),8.7,12)
                    cyl(BRASS,(x,35,z),(x,40,z),3,8)
                    box(GLASS,x,25,z-8,5,11,1)
                box(BRASS,x,40,1,3,2,53)
            box(RUST,0,41,25,63,2,4)
        else:
            for s in [-1,1]:
                x=s*18
                cyl(JADE,(x,5,2),(x,36,2),17,20)
                for y in [6,18,32]: cyl(IRON,(x,y,2),(x,y+2,2),17.7,20)
                cyl(TRIM,(x,36,2),(x,39,2),12,16)
                cyl(BRASS,(x,9,-14),(x,9,-28),4,10)
                cyl(RUST,(x,8,-25),(x,19,-25),2,10)
                cyl(RED,(x,19,-25),(x,21,-25),5,12)
                box(GLASS,x,24,-15,4,16,2)
        finish(folder,name)
        collision(folder,name,80,40,80)
    for i in range(10):
        a=i*tau/10
        angled_box(SILVER,7*cos(a),7*sin(a),0,12,2,2,rz=a+.25)
    cyl(BRASS,(0,0,-2),(0,0,2),4,12)
    finish(folder,'Impeller')
    box(LIGHT,0,0,0,5,2,2)
    finish(folder,'Indicator')
    # Insert lies between the static lens and the three cage wires.
    cyl(LIGHT,(0,0,-.03),(0,0,.025),2.31,24)
    finish(folder,'GunLens')


def faucet(folder):
    # The face is -Z. Twin skids, enamelled pressure vessel, sight glass,
    # analog gauge, bent copper spout and slotted drainage tray.
    box(IRON,0,.55,0,11,1.1,10)
    box(JADE,0,2,1,10,2.5,7)
    for s in (-1,1):
        box(RUST,4.7*s,7.6,3.2,.8,14,1.3)
        for z in (-4,4):
            cyl(BRASS,(4.7*s,1,z),(4.7*s,1.4,z),.42,6)
    cyl(JADE,(-1.1,3,1),(-1.1,14,1),3.2,16)
    for y in (3,6.5,12.6,14):
        cyl(TRIM,(-1.1,y,1),(-1.1,y+.48,1),3.4,16)
    cyl(IRON,(-1.1,14.45,1),(-1.1,15.3,1),2.55,16)
    cyl(BRASS,(-1.1,15,1),(-1.1,16.4,1),1.2,8)
    cyl(BRASS,(3.6,0,.8),(3.6,14,.8),.77,10)
    cyl(TRIM,(3.6,13.5,.8),(.7,13.5,.8),.8,10)
    for y in (4,9,13.5):
        cyl(IRON,(3.6,y-.44,.8),(3.6,y+.44,.8),1,8)
    box(DARK,-3.85,8.5,-2.1,1.6,9,1.3)
    box(GLASS,-3.85,8.5,-2.83,.86,8,.3)
    for i in range(6):
        box(IVORY,-3.04,4.9+1.44*i,-2.86,.54,.13,.3)
    cyl(BRASS,(.1,11,-1.4),(.1,11,-3),2.07,16)
    cyl(IVORY,(.1,11,-3),(.1,11,-3.19),1.75,16)
    for i in range(9):
        a=tau*(i-1)/12
        cyl(RED if i==0 else DARK,(.1+1.4*cos(a),11+1.4*sin(a),-3.18),
            (.1+1.4*cos(a),11+1.4*sin(a),-3.26),.13,6)
    cyl(TRIM,(2,7,1),(2,7,-4.35),.5,10)
    cyl(BRASS,(2,7,-4),(2,5.65,-4),.52,10)
    cyl(BRASS,(2,7,-2.4),(2,8.4,-2.4),.28,8)
    box(RED,2,8.45,-2.4,2.5,.35,.65)
    box(IRON,1.6,2.4,-3.7,5.5,.46,2.6)
    for i in range(7): box(SILVER,-.64+i*.75,2.72,-3.7,.37,.22,2.34)
    finish(folder,'ServiceTap')
    collision(folder,'ServiceTap',11,16.4,10)
    box(LIGHT,0,0,0,.96,.59,.24)
    finish(folder,'SightFloat')
    box(RED,.62,0,0,1.65,.19,.12)
    cyl(IRON,(0,0,-.15),(0,0,.15),.32,10)
    finish(folder,'TapNeedle')


def distribution(folder):
    # A low, riveted black receiver with a red pump, pressure gauge,
    # brass strainer and two lines disappearing through the deck.
    box(IRON,0,1,0,15,2,11)
    cyl(DARK,(-6.5,6,1),(2.5,6,1),4.1,16)
    for x in (-6,-4,1,2):
        cyl(RUST if x in (-6,2) else TRIM,(x-.3,6,1),(x+.3,6,1),4.35,16)
    for x in (-5,0):
        box(IRON,x,2,1,1.4,3,9)
    box(RED,5,5,0,4.5,7,7)
    cyl(IRON,(5,5,-3.5),(5,5,-4.4),2.25,12)
    for j in range(5):
        box(TRIM,5,3.6+j*.7,-4.5,2.5,.24,.4)
    cyl(BRASS,(-2,9,1),(-2,13,1),.75,10)
    cyl(BRASS,(-2,12.5,1),(5,12.5,1),.75,10)
    cyl(BRASS,(5,8,1),(5,13,1),.75,10)
    cyl(IRON,(-2,13,1),(-2,13,-1.5),2.5,16)
    cyl(IVORY,(-2,13,-1.5),(-2,13,-1.7),2.1,16)
    beam(RED,(-2,13,-1.8),(-.9,14,-1.8),.34)
    for x in (-6,6):
        cyl(TRIM,(x,0,-4),(x,5,-4),.75,8)
        cyl(TRIM,(x,5,-4),(x,5,1),.75,8)
        box(STRIPE,x,2,-4,2,.65,2)
    for x in range(-4,1):
        box(STRIPE,x,6,-3.2,.62,.66,.25)
    finish(folder,'OilInlet')
    collision(folder,'OilInlet',15,16,11)

    # Draw at the simulation radius. Separate segments avoid any filled disc.
    for i in range(96):
        a,b=i*tau/96,(i+.84)*tau/96
        beam('range',(150*cos(a),0,150*sin(a)),(150*cos(b),0,150*sin(b)),1.2)
        if i%8==0:
            beam('range',(144*cos(a),0,144*sin(a)),(150*cos(a),0,150*sin(a)),1.9)
    (folder/'PipeRange.mesh').write_bytes(build_multimat_mesh_bytes(
        [(b'Range',b'FBSkyBeacon',parts.pop('range'),1/40)]))


def generate(folder):
    distribution(folder)
    skin(folder)
    walks(folder)
    floors(folder)
    import sky_machinery
    sky_machinery.generate(folder)
    machinery(folder)
    faucet(folder)
