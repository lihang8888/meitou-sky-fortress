"""Surface atlas and world-density UVs for the Meitou airship fittings."""
from sky_facility_textures import np, encode_bgra8_dds, value_noise
from build_sky_hull_mesh import parts, cyl, beam, box, angled_box, quad, tri
from build_flat_deck_model import build_multimat_mesh_bytes, project_uv
from math import sin, cos, pi, tau, floor

IRON, RUST, TRIM, DARK, PLATE, LIGHT, BRASS, STRIPE, SILVER, RUBBER, GLASS, GRILLE, IVORY, RED, WOOD, JADE = range(16)
TILE = 24


def atlas(folder):
    # Padding protects each finish at the first three mip levels.
    n = 256
    diffuse = np.zeros((n*4,n*4,4),dtype='uint8')
    normals = diffuse.copy()
    colors = [(76,77,70),(147,53,27),(164,97,54),(46,40,34),
              (118,108,88),(255,201,103),(197,148,71),(195,130,43),
              (163,164,144),(15,15,16),(63,120,124),(82,76,59),
              (207,191,147),(183,44,21),(105,63,32),(57,87,78)]
    y,x = np.mgrid[:n,:n]
    for i, base in enumerate(colors):
        def noise(f): return value_noise(n,f,6101+i*79+f)
        broad, salt, grit = noise(7), noise(53), noise(220)
        corrosion = broad*.6+noise(19)*.5+salt*.32+grit*.14
        metal = np.full((n,n,3), base, dtype=float)
        height = grit*.15+salt*.25
        if i == STRIPE:
            metal[((x+y)//44)%2==0] = (43,40,34)
        if i == GRILLE:
            raised = ((x+y)%26<5) | ((x-y)%26<5)
            metal[~raised] = (28,25,22)
            height += raised*2.2
        if i == WOOD:
            metal += 10*noise(17)[y//7,x,None]
            height += noise(43)[y//9,x]
        if i not in (GLASS, LIGHT, RUBBER):
            patina = np.clip((corrosion-.49)*2,0,1)[...,None]
            metal += patina*(np.array([108,56,28])-metal)
            worn = np.clip((-corrosion-1.05)*2,0,1)[...,None]
            metal += worn*(np.array([166,148,118])-metal)*.73
            height -= patina[:,:,0]*.72
            scratch = ((x+3*y+2*salt)%73<1.6) & (noise(12)>.4)
            metal[scratch] += 54
            height[scratch] -= .8
        if i in (IRON,PLATE,RUST,JADE,IVORY):
            edge = np.minimum((x+20)%128,(y+16)%128)
            metal[edge<2] *= .36
            metal[edge==2] += 34
            height[edge<2] -= 1
            rivet = ((x+9)%128)**2+((y+5)%128)**2
            metal[rivet<42] *= .42
            metal[rivet<21] += 78
            height[rivet<21] += 2
        if i in (LIGHT,GLASS):
            metal += (21*np.cos((x+y)/17)+12*np.cos(y/4))[:,:,None]
            height *= .1
        else:
            metal += (grit*8+salt*6+broad*9)[:,:,None]
        h,w = i//4*n,i%4*n
        dst = diffuse[h:h+n,w:w+n]
        dst[:,:,:3] = np.clip(metal,0,255)
        dst[:,:,3] = 255
        dy, dx = np.gradient(height)
        normal = np.stack((-dx,dy,np.full_like(dx,1.65)),axis=-1)
        normal /= np.linalg.norm(normal,axis=2,keepdims=True)
        dest=normals[h:h+n,w:w+n]
        dest[:,:,:3]=127.5*(normal+1)
        dest[:,:,3]=185 if i in (TRIM,SILVER,GLASS) else 65
    for name,pixels in [('DIF',diffuse),('NML',normals)]:
        (folder/('FBSkyFoundry_'+name+'.dds')).write_bytes(encode_bgra8_dds(pixels))


def split(poly, axis, edge):
    left,right=[],[]
    for a,b in zip(poly,poly[1:]+poly[:1]):
        x,y=a[axis]-edge,b[axis]-edge
        if x<=0: left.append(a)
        if x>=0: right.append(a)
        if x*y<0:
            p=tuple(v+(w-v)*x/(x-y) for v,w in zip(a,b))
            left.append(p)
            right.append(p)
    return left,right


def tiled(faces):
    for a,b,c,n in faces:
        major=max(range(3),key=lambda k:abs(n[k]))
        polygons=[[a,b,c]]
        for axis in range(3):
            if axis==major: continue
            start,_,stop=sorted(p[axis] for p in (a,b,c))
            for i in range(floor(start/TILE)+1, int(np.ceil(stop/TILE))):
                polys=[]
                for poly in polygons:
                    polys.extend(piece for piece in split(poly,axis,i*TILE) if len(piece)>2)
                polygons=polys
        for poly in polygons:
            for i in range(2,len(poly)):
                yield poly[0],poly[i-1],poly[i],n


def uv(key,p,n,a,b,c):
    tile=int(key)
    x,y=project_uv(p,n,1/TILE)
    u,v=project_uv(tuple(a[k]+b[k]+c[k] for k in range(3)),n,1/(3*TILE))
    return ((tile%4+.035+.93*(x-floor(u)))/4,(tile//4+.035+.93*(y-floor(v)))/4)


def finish(folder,name):
    mesh=build_multimat_mesh_bytes([(str(m).encode(),b"FBSkyFoundry",list(tiled(t))) for m,t in parts.items()],uv_mapper=uv)
    (folder/(name+".mesh")).write_bytes(mesh)
    parts.clear()
