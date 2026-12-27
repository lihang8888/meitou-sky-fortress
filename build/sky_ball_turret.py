"""Generate the remote gun desk, yaw cradle and concentric pitch sphere."""
from pathlib import Path
import sys
from build_sky_hull_mesh import build_col_xml
from sky_hardware import (parts, cyl, box, beam, angled_box, finish, atlas, cos, sin, tau,
                          IRON, RUST, TRIM, DARK, PLATE, LIGHT, BRASS, STRIPE, SILVER, GRILLE, RED)


def drum(m, y, radius, h):
    cyl(m, (0, y-h/2, 0), (0, y+h/2, 0), radius, 32)


def console():
    # Operator stands on the open rear half of the plinth.
    drum(IRON, .35, 10, .7)
    drum(TRIM, .76, 9.3, .22)
    drum(GRILLE, .9, 8.8, .24)
    for i in range(12):
        x, z = 9.55*cos(i*tau/12), 9.55*sin(i*tau/12)
        cyl(TRIM, (x,.65,z), (x,.92,z), .31, 6)
    # Fixed pilot light. The live luminous insert follows the console,
    # independent of the moving searchlight on the barrel cradle.
    for side in (-1,1):
        beam(TRIM,(side*5,8,5),(side*5,20,4),.65)
        beam(IRON,(side*5,20,4),(side*5,20,-1),.8)
        box(BRASS,side*3.9,19,-1,1,2.3,2.2)
    box(IRON,0,20.3,-1,11,.8,3.6)
    box(DARK,0,19,.4,8,2,.6)
    box(IRON, 0, 5, 4, 11, 8, 4)
    box(STRIPE, 0, 9.8, 4, 13, 3, 5)
    angled_box(DARK, 0, 11.6, 3, 12, 1, 4, -.5)
    for x in (-3.8, 0, 3.8):
        cyl(TRIM, (x,11,3.4), (x,12.3,2.7), 1.42, 16)
        cyl(LIGHT, (x,12.3,2.7), (x,12.43,2.63), 1.09, 16)
        beam(DARK, (x,12.5,2.57), (x+.62,12.74,3.06), .14)
    for side in (-1,1):
        x = side*6
        cyl(TRIM, (x,8.5,3), (x,11,-1.4), .38)
        cyl(DARK, (x,11,-1.4), (x,13,-1.4), .52)
        beam(IRON, (x,1,3), (x,8,4), 1.7)
        for i in range(4):
            box(TRIM, side*3, 3+i*1.2, 1.9, 4, .28, .55)


def keel():
    # The stern bevel rises above the flat belly. Extend the fixed collar
    # into the hull so the bearing is supported even near the aft corners.
    drum(IRON, -86, 12, 24)
    for y in (-96,-91,-86,-81):
        drum(TRIM,y,12.5,1.2)


def yoke():
    # Ship underside is y=33 in the cradle frame.
    for mat, y, radius, h in [(IRON,32,16,4),(RUST,29,13.7,2),(TRIM,26,10,4),
                              (DARK,21,9,7),(TRIM,17,11,2),(IRON,15,14,3)]:
        drum(mat, y, radius, h)
    for i in range(12):
        x,z = 9*cos(i*tau/12), 9*sin(i*tau/12)
        cyl(IRON, (x,17,z), (x,26,z), .76)
    for side in (-1,1):
        x = side*12.2
        beam(IRON, (x,0,0), (x,15,0), 3.2, 5.3)
        beam(RUST, (x,1,0), (side*9,15,0), 4, 2.4)
        for mat, offset, size in [(IRON,13.7,4.4),(TRIM,14.3,3.3),(DARK,14.7,2.2)]:
            cyl(mat,(side*9,0,0),(side*offset,0,0),size,16)
        for i in range(6):
            y,z = 2.9*cos(i*tau/6), 2.9*sin(i*tau/6)
            cyl(IRON,(side*14,y,z),(side*14.8,y,z),.37,6)


def shell():
    # Open recoil carriage. The six launching tubes share one bore circle.
    cyl(IRON,(-10,0,0),(10,0,0),4.2,16)
    cyl(DARK,(0,0,-9),(0,0,4),5.5,16)
    for z in (-8.5,-6,3):
        cyl(TRIM,(0,0,z-.4),(0,0,z+.4),5.85,16)
    for s in (-1,1):
        box(RUST,s*6.75,0,-2,1.65,10.2,12)
        beam(PLATE,(s*6,4,-8),(s*5,2,6),2,2.3)
        box(GRILLE,s*7.73,0,-4,.5,6,6.4)
        for y in (-4,4):
            for z in (-7,-2,2):
                cyl(BRASS,(s*7.4,y,z),(s*8.2,y,z),.41,6)
        cyl(IRON,(s*6,-3,-8),(s*6,-3,6),1.54)
        cyl(SILVER,(s*6,-3,6),(s*6,-3,9),1.06)
        box(STRIPE,s*5.95,-3,9,2.4,2.5,1)
    # Caged searchlight above the barrel cluster.
    box(IRON,0,5.6,-.5,6,2,6)
    for mat,z0,z1,r in [(RUST,-4,2.4,2.65),(BRASS,2.4,3.3,2.85),(LIGHT,3.3,3.6,2.32)]:
        cyl(mat,(0,7.45,z0),(0,7.45,z1),r,16)
    for i in (-1,0,1):
        box(IRON,i*1.26,7.45,3.69,.19,4.5,.19)
    box(DARK,0,10,1,5.6,.4,7.5)


def rotor():
    # Local +Z is the line of fire. The cradle, pistons and lamp stay fixed.
    cyl(DARK,(0,0,3.8),(0,0,11.6),1.15,12)
    cyl(BRASS,(0,0,11.6),(0,0,12.2),.86,8)
    cyl(IRON,(0,0,-9),(0,0,-9.55),4.95,18)
    for i in range(6):
        a=tau*i/6
        x,y=3.36*cos(a),3.36*sin(a)
        for mat,z0,z1,r in [(SILVER,3,15.7,1.23),(IRON,4,6.2,1.5),(TRIM,12,13,1.48),
                            (IRON,15.4,16.7,1.48),(DARK,16.7,16.8,1.07)]:
            cyl(mat,(x,y,z0),(x,y,z1),r,12)
        # A single painted sleeve and two service bands make the rotation
        # readable even when the six identical bores alias at high time scale.
        if i==0:
            cyl(STRIPE,(x,y,6.25),(x,y,9.75),1.29,12)
            cyl(RED,(x,y,13.15),(x,y,15.2),1.29,12)
        elif i==2:
            cyl(BRASS,(x,y,8.2),(x,y,9.1),1.29,12)
        cyl(BRASS,(x,y,-9),(x,y,-10.5),1.28)
    for i in range(16):
        def point(a): return (5.1*cos(a),5.1*sin(a),11)
        beam(STRIPE if i in (0,15) else RUST,point(i*tau/16),point((i+1)*tau/16),1.1,1.5)


if __name__ == "__main__":
    box("desk",0,7,2,16,14,10)
    box("base",0,.5,0,18,1,18)
    collision = build_col_xml("BallConsole_COL.xml", [("Console",parts.pop("desk")),("Plinth",parts.pop("base"))])
    (Path(sys.argv[1]) / "BallConsole_COL.xml").write_bytes(collision)
    for name, build in [("BallKeel",keel), ("BallConsole",console), ("BallYoke",yoke), ("BallShell",shell), ("BallRotor",rotor)]:
        build()
        finish(Path(sys.argv[1]),name)
    from sky_outfit import outfit
    folder=Path(sys.argv[1])
    atlas(folder)
    outfit(folder)
    from sky_camp import camp
    camp(folder)
