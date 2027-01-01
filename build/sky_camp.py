"""High camp. Origins are on the last 0.5 m of the supporting deck."""
from random import Random
from math import cos, sin, pi
from sky_hardware import (WOOD, TRIM, DARK, IRON, RUST, JADE, PLATE, RUBBER,
                          LIGHT, STRIPE, IVORY, BRASS, GRILLE, box, beam, cyl, quad)
from sky_machinery import save, loom
from sky_hold import collision


def railing(folder):
    # 3 m lengths, endpoints share posts. Keep sight lines across the camp.
    for i in range(3):
        for x in (-14.6,14.6):
            cyl(WOOD if i==1 else IRON,(x,-2,-1),(x,11+i,-1),.74,6)
            for y in (1,8.3):
                box(TRIM,x,y,-1,1.85,1.25,1.85)
        if i!=1:
            loom((-14,10,-1),(14,10,-1),2.3,.62,TRIM)
            loom((-14,6,-1),(14,6,-1),1.8,.4,DARK)
        else:
            beam(WOOD,(-15,9,-1),(15,10,-1),1.1,1.65)
            beam(IRON,(-14,2,-1),(14,8,-1),.6)
        if i==2:
            box(JADE,-4,5,-.3,16,6,.45)
            box(IVORY,-8,5,0,1,5,.3)
            box(RUST,6,5,-.3,3,6,.5)
        save(folder,'FBSkyFence'+str(i))


def steps(run,rise,bare=False):
    n=round(run/4)
    for j in range(n):
        z=5+(j+.5)*run/n
        y=(j+(1 if rise>0 else 0))*rise/n
        box(WOOD if j%5 else GRILLE,0,y-.72,z,30,1.44,run/n-.12)
        box(TRIM if j%4 else STRIPE,0,y-.23,z-(1 if rise>0 else -1)*run/n/2,30,.52,.5)
    for side in (-1,1):
        x=side*14.7
        beam(IRON,(x,-2,5),(x,rise-2,5+run),2,3)
        beam(TRIM,(x,11,5),(x,rise+11,5+run),1.15)
        beam(DARK,(x,5,5),(x,rise+5,5+run),.6)
        for j in range(6):
            y,z=rise*j/5,5+run*j/5
            cyl(IRON,(x,y-3,z),(x,y+12,z),.78,6)
            box(RUST,x,y-1,z,2.5,3,2.5)
            if j:
                beam(IRON,(x,y-rise/5-2,z-run/5),(x,y-10,z),1.3)
                beam(TRIM,(x,y-10,z),(x,y-2,z),1.1)
        if bare and rise==84:
            # Clamp the upper stringer into the inboard curve of the envelope.
            beam(IRON,(x,rise-3,run+3),(x,rise-34,run+12),3)
            beam(TRIM,(x,rise-22,run-17),(x,rise-31,run+11),2)
            box(RUST,x,rise-32,run+12,7,5,7)
        elif rise==84:
            # Outboard bearer tied back into the side mounting plate.
            box(IRON,x,-4,2,4,11,8)
            beam(IRON,(x,-8,3),(x,rise-10,run+36),2.8)
            beam(RUST,(x,rise-9,run+36),(x,rise-3,run+52),2.2)
            for j in range(1,5):
                u=j/5
                beam(DARK,(x,-8+u*(rise-2),3+u*(run+33)),(x,rise*u-2,5+run*u),1.6)
        box(TRIM,x,rise+13,run+5,3.2,3.5,3.2)
        box(LIGHT,x,rise+13,run+5,3.4,2.1,3.4)
        box(DARK,x,rise+15,run+5,4,.6,4)


def deck(folder,name,w,d,run=0,y=0):
    rng=Random(name)
    octagon=name=='SkyLookout'
    start=5+run
    finish=start+d
    def width(z):
        return w/2-max(0,30-min(z-start,finish-z)) if octagon else w/2
    # Split the decking into irregular sheaves of boards with individually
    # broken joints, battered iron splice plates and open seams.
    box(DARK,0,-.4,2.5,min(26,w),1.2,6)
    box(TRIM,0,.25,0,8,.6,6)
    for x in (-3,3): cyl(BRASS,(x,.46,0),(x,.85,0),.63,6)
    if run: steps(run,y,d==0)
    if not d:
        box(IRON,0,y-2,finish-1,31,3,2)
        save(folder,name)
        return
    for j in range(d//5):
        z=start+j*5+2.5
        span=width(z)
        x=-span
        while x<span-.1:
            n=min(span-x,rng.uniform(22,54))
            if span-x-n<14: n=span-x
            material=rng.choice([WOOD,WOOD,WOOD,WOOD,WOOD,TRIM,PLATE,GRILLE])
            box(material,x+n/2,y-.75+rng.uniform(-.09,.09),z,n-.24,1.45,4.78)
            if n>12:
                box(DARK,x+2,y-.02,z,.58,.32,.58)
                if rng.random()<.24:
                    box(rng.choice([JADE,RUST,IRON]),x+3,y+.11,z,5,.22,3.4)
            x+=n
    for j in range(d//30+1):
        z=start+j*30
        b=width(z)
        box(IRON,0,y-3,z,2*b,3,2.7)
        for side in (-1,1):
            x=side*(b-2)
            box(RUST,x,y-3,z,3.8,5,3.5)
            if j<d//30:
                xx=side*(width(z+30)-2)
                beam(WOOD,(x,y-2,z),(xx,y-2,z+30),3)
                beam(IRON,(x,y-4,z),(xx,y-11,z+15),1.6)
                beam(IRON,(xx,y-11,z+15),(xx,y-4,z+30),1.6)
                beam(TRIM,(x,y-11,z),(xx,y-11,z+30),1.8)
                cyl(DARK,(x,y-12,z),(x,y-1,z),1.1,6)
                if octagon and x!=xx:
                    beam(TRIM,(x,y+10,z),(xx,y+10,z+30),1.1)
                    beam(DARK,(x,y+5,z),(xx,y+5,z+30),.6)
                    for xp,zp in ((x,z),(xx,z+30)):
                        beam(IRON,(xp,y-1,zp),(xp,y+11,zp),1.4)
        if w>=60:
            beam(TRIM,(-b+2,y-4,z),(0,y-10,z),1.5)
            beam(TRIM,(0,y-10,z),(b-2,y-4,z),1.5)
    for x in range(-w//2+15,w//2,30):
        trim=15 if octagon and abs(x)>30 else 0
        box(WOOD,x,y-3,start+d/2,2.3,3,d-2*trim)
    for side in (-1,1):
        loom((0,y-6,start+3),(side*(w/2-6),y-6,start+d*.5),6,.75,RUBBER)
    if y==84:
        # Hull cross-section at the three midship stations, in mount space.
        # Lay the bands on the skin and bolt the two saddles to the crown.
        for x in (-21,21):
            def skin(i):
                a=pi*i/24
                return x,-40+110*sin(a),152+121*cos(a)
            for i in range(24):
                beam(DARK,skin(i),skin(i+1),3.5)
                if i%4==0:
                    box(TRIM,*skin(i),4.5,4.5,4.5)
            beam(IRON,(x,70,152),(x,81,144),4)
            beam(TRIM,(x,70,152),(x,81,114),3)
        # Wide clamps across the saddle, independent of any later platforms.
        for x in (-21,21):
            box(IRON,x,y-10,start+d*.55,6,8,d*.9)
            for z in (start+8,finish-8):
                box(TRIM,x,y-14,z,8,3,6)
                beam(DARK,(x,y-10,z),(x*.55,y-3,z),2)
    save(folder,name)


def link(folder,index,run,shift):
    # One site and one mesh. Splice the girders and repeat short boards
    # instead of rescaling the texture or widening the sockets on a skew.
    def p(x,y,z):
        return (x+z*shift/run,y,z+5)
    bays=run//15
    for i in range(3*bays):
        z=i*5
        m=(WOOD,PLATE,WOOD,GRILLE,WOOD,WOOD)[i%6]
        def corners(y):
            return [p(x,y,z+v) for x,v in [(-14.7,.08),(14.7,.08),(14.7,4.92),(-14.7,4.92)]]
        a,b=corners(0),corners(-1.3)
        quad(m,*a,(0,1,0))
        quad(DARK,*b,(0,-1,0))
        for j,d in enumerate([(0,0,-1),(1,0,0),(0,0,1),(-1,0,0)]):
            k=(j+1)%4
            quad(TRIM if i%3==0 else IRON,a[j],b[j],b[k],a[k],d)
        for x in (-10,10):
            box(BRASS,*p(x,.08,z+2.5),.67,.25,.7)
    for j in range(bays+1):
        z=j*15
        beam(RUST,p(-15,-2,z),p(15,-2,z),1.6,2)
        if j in (0,bays):
            beam(STRIPE,p(-12,.17,z),p(12,.17,z),1.2,.34)
        if j<bays:
            s=1 if j%2 else -1
            beam(IRON,p(-11*s,-3,z),p(11*s,-3,z+15),1.3,1.8)
    for s in (-1,1):
        x=s*14
        for j in range(bays):
            z=j*15
            beam(IRON if j%2 else TRIM,p(x,-2.2,z),p(x,-2.2,z+15),2.2,3.2)
            beam(DARK,p(x,-4,z),p(x,-4,z+15),2.5,.6)
        for j in range(0,bays+1,2):
            z=j*15
            if j<bays:
                end=min(run,z+30)
                beam(TRIM,p(x,10,z),p(x,10,end),1.05)
                beam(DARK,p(x,4,z),p(x,4,end),.6)
                beam(IRON,p(x,1,z),p(x,9,end),.55)
        for j in sorted(set(range(0,bays+1,2))|{bays}):
            z=j*15
            beam(IRON,p(x,-3,z),p(x,11,z),1.2)
            box(RUST,*p(x,1,z),2.4,3.1,2.5)
            if j in (0,bays):
                box(LIGHT,*p(x,10.6,z),1.9,1.6,1.9)
                box(DARK,*p(x,11.7,z),2.3,.6,2.3)
    save(folder,f"SkyLink{index:02d}")


def camp(folder):
    for n in range(8):
        for i,shift in enumerate((0,-15,15,-30,30)):
            link(folder,n*5+i,15*(n+1),shift)
    collision(folder,'HighMount',8,1,8)
    railing(folder)
    # One salvaged boxed girder, along local Y. End shoes, twin uprights,
    # lattice web, pale service stripe and brass anchor bolts.
    for x in (-1.65,1.65):
        box(IRON,x,12,0,1.45,24,2.3)
        for y in (1,23):
            cyl(BRASS,(x,y,-2.1),(x,y,2.1),.44,6)
    for j in range(3):
        s=(-1)**j
        beam(TRIM,(-s*1.7,j*8,0),(s*1.7,j*8+8,0),1.1,1.2)
    for y in (.8,23.2):
        box(RUST,0,y,0,6,1.6,4)
    box(STRIPE,0,16,0,5,1.4,2.9)
    save(folder,'FBSkyCampBrace')
    box(RUST,0,.32,0,9,.3,4)
    box(TRIM,0,.55,0,1.4,.2,4.25)
    for x in (-3,3): cyl(BRASS,(x,.35,0),(x,.7,0),.49,6)
    save(folder,"FBSkyPatchPlate")
    for spec in [('SkyAscent',60,60,100,84),('SkyCamp',60,60),('SkyLane',60,120),
                 ('SkyMarket',120,120),('SkyLookout',120,120),('SkySpan',30,60),
                 ('SkyLongSpan',30,120),('SkySteps',60,60,60,40),
                 ('SkyTallSteps',60,60,120,80),('SkyBroad',120,60),
                 ('SkyClimb',30,0,100,84),('SkyFlight',30,0,60,40),
                 ('SkyStairway',30,0,120,80),('SkyDescent',30,0,60,-40),
                 ('SkyLongDescent',30,0,120,-80),('SkyLanding',30,30)]:
        deck(folder,*spec)
