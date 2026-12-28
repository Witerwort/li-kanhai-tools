// Flat-top hex coordinates in the field's affine coordinate system.
const mapWarp = [1.2768251, .019778417, -115.52029, -.00081229955, 1.1286794, -31.394957];
const hexCorners = [[2/3,0],[1/3,.5],[-1/3,.5],[-2/3,0],[-1/3,-.5],[1/3,-.5]];
const stagger = x => x % 2 === 0 ? .25 : -.25;

// Intersect the same two triangles per sample square that the WebGL mesh draws.
// Walk squares from the eye outward so a ridge occludes anything behind it.
function traceHeightMesh(origin, direction, vertices, side, step, near=.5, far=6000) {
  const [ox,oy,oz]=origin, [dx,dy,dz]=direction;
  const size=(side-1)*step, tiny=1e-9;
  let entry=near, limit=far;
  for (const [start,speed] of [[ox,dx],[oz,dz]]) {
    if (Math.abs(speed)<tiny) {
      if (start<0||start>size) return null;
      continue;
    }
    const a=-start/speed,b=(size-start)/speed;
    entry=Math.max(entry,Math.min(a,b));
    limit=Math.min(limit,Math.max(a,b));
  }
  if (entry>limit) return null;

  const initial=coordinate=>Math.min(side-2,Math.max(0,Math.floor(coordinate/step)));
  let col=initial(ox+entry*dx), row=initial(oz+entry*dz);
  const sx=Math.abs(dx)<tiny?0:Math.sign(dx);
  const sz=Math.abs(dz)<tiny?0:Math.sign(dz);
  while (entry<=limit+tiny&&col>=0&&row>=0&&col<side-1&&row<side-1) {
    const x=col*step,z=row*step;
    const crossX=sx?(x+(sx>0?step:0)-ox)/dx:Infinity;
    const crossZ=sz?(z+(sz>0?step:0)-oz)/dz:Infinity;
    const end=Math.min(limit,crossX,crossZ);
    const i=(row*side+col)*8, below=i+side*8;
    const a=vertices[i+1], b=vertices[i+9], c=vertices[below+1], d=vertices[below+9];
    const localX=ox-x, localZ=oz-z;
    const diagonal=localX+localZ-step;
    const diagonalSpeed=dx+dz;
    const hit=(base,xSlope,zSlope,sign)=>{
      let from=entry,to=end;
      if (Math.abs(diagonalSpeed)<tiny) {
        if (diagonal*sign>tiny) return Infinity;
      } else {
        const split=-diagonal/diagonalSpeed;
        if (diagonalSpeed*sign>0) to=Math.min(to,split);
        else from=Math.max(from,split);
      }
      if (from>to+tiny) return Infinity;
      const offset=base+xSlope*localX+zSlope*localZ-oy;
      const speed=dy-xSlope*dx-zSlope*dz;
      if (Math.abs(speed)<tiny) return Math.abs(offset)<tiny?from:Infinity;
      const t=offset/speed;
      return t>=from-tiny&&t<=to+tiny?t:Infinity;
    };
    const closer=Math.min(hit(a,(b-a)/step,(c-a)/step,1),
      hit(b+c-d,(d-c)/step,(d-b)/step,-1));
    if (Number.isFinite(closer)) return [ox+closer*dx,oz+closer*dz];
    if (end>=limit) return null;
    if (crossX<=end+tiny) col+=sx;
    if (crossZ<=end+tiny) row+=sz;
    entry=end;
  }
  return null;
}

function fieldToGrid(x,z,shiftX,shiftY,fieldGrid) {
  if(fieldGrid) {
    const [a,b,dx,dz]=fieldGrid;
    return [(x-shiftX-a)/dx,(z-shiftY-b)/dz];
  }
  const [a,b,c,d,e,f]=mapWarp;
  const u=(x-shiftX)/4, v=(z-shiftY)/4;
  return [(a*u+b*v+c)*220/512-.5,(d*u+e*v+f)*220/512-.5];
}

function gridToField(x,y,shiftX,shiftY,fieldGrid) {
  if(fieldGrid) {
    const [a,b,dx,dz]=fieldGrid;
    return [a+x*dx+shiftX,b+y*dz+shiftY];
  }
  const [a,b,c,d,e,f]=mapWarp;
  const u=(x+.5)*512/220-c, v=(y+.5)*512/220-f;
  const det=a*e-b*d;
  return [4*(e*u-b*v)/det+shiftX,4*(a*v-d*u)/det+shiftY];
}

function gridCell(u,v) {
  let best, shortest=Infinity;
  for (let i=0;i<2;i++) {
    const x=Math.floor(u)+i, y=Math.floor(v-stagger(x)+.5);
    const distance=.75*(u-x)**2+(v-y-stagger(x))**2;
    if (distance<shortest) { best=[x,y]; shortest=distance; }
  }
  return best;
}

const ruleGridShader=`
uniform highp usampler2D uRules;
uniform vec3 uGridX,uGridY;
uniform bool uWaterMismatch,uRuleGrid,uTerritoryFill;
uniform int uTerritoryMode;
uniform int uSelectedArea,uSelectedCity;
uniform ivec2 uSelectedTile;

float offsetRow(int col) { return (col & 1)==0 ? 0.25 : -0.25; }
ivec2 ruleCell(vec2 p) {
  int x=int(floor(p.x));
  float y0=floor(p.y-offsetRow(x)+0.5);
  float y1=floor(p.y-offsetRow(x+1)+0.5);
  vec2 d0=p-vec2(float(x),y0+offsetRow(x));
  vec2 d1=p-vec2(float(x+1),y1+offsetRow(x+1));
  vec2 metric=vec2(0.75,1.0);
  return dot(d0*d0,metric)<=dot(d1*d1,metric)?ivec2(x,int(y0)):ivec2(x+1,int(y1));
}
bool insideRules(ivec2 tile) {
  return all(greaterThanEqual(tile,ivec2(0))) && all(lessThan(tile,ivec2(220)));
}
uvec4 ruleAt(ivec2 tile, int page) {
  if (!insideRules(tile)) return uvec4(0u);
  return texelFetch(uRules,tile+ivec2(0,page*220),0);
}
vec3 territoryColor(uint area) {
  vec3 hue=fract(float(area)*0.61803398875+vec3(0.0,0.6666667,0.3333333));
  return clamp(abs(hue*6.0-3.0)-1.0,0.0,1.0)*0.7+0.25;
}
vec3 decorateRules(vec3 color, vec2 p, ivec2 tile, uvec4 info) {
  vec2 delta=p-vec2(float(tile.x),float(tile.y)+offsetRow(tile.x));
  vec3 sides=vec3(delta.y,0.75*delta.x+0.5*delta.y,-0.75*delta.x+0.5*delta.y);
  vec3 edge=0.5-abs(sides);
  float pixel=max(fwidth(p.x),fwidth(p.y));
  float line=1.0-smoothstep(0.0,max(0.013,pixel*0.85),min(edge.x,min(edge.y,edge.z)));
  if(uRuleGrid) color=mix(color,vec3(0.9,0.82,0.64),line*0.28);
  if(all(equal(tile,uSelectedTile)))
    color=mix(color,vec3(0.22,1.0,0.86),line);
  uvec4 meta=ruleAt(tile,1);
  if(meta.a!=0u) color=mix(color,vec3(0.22,1.0,0.86),0.23+0.52*line);
  if(uTerritoryMode==0) return color;
  uint area=info.b+256u*info.a;
  uint id=uTerritoryMode==1?area:meta.r;
  uint mask=uTerritoryMode==1?meta.g:meta.b;
  int selected=uTerritoryMode==1?uSelectedArea:uSelectedCity;
  if(uTerritoryFill && id!=0u) color=mix(color,territoryColor(id),int(id)==selected?0.26:0.15);
  float border=1.0;
  for(int i=0;i<3;i++) {
    uint bit=1u<<uint(2*i+(sides[i]<0.0?1:0));
    if((mask&bit)!=0u) border=min(border,edge[i]);
  }
  float outline=1.0-smoothstep(0.0,max(0.023,pixel*0.77),border);
  outline*=1.0-smoothstep(0.24,0.66,pixel);
  return mix(color,uTerritoryMode==1?vec3(1.0,0.98,0.91):vec3(0.70,0.92,1.0),outline*0.74);
}
`;

function buildRuleTexture(data, edits, materialSet, defaultPalette, selection=new Set()) {
  const side=220, page=side*side*4;
  const bytes=new Uint8Array(page*2);
  const cities=new Map(data.regions.map(region=>[region.id,region.city]));
  const effective=(x,y)=>edits.get(`${x},${y}`);
  const areaAt=(x,y)=>effective(x,y)?.area ?? data.area[y]?.[x] ?? 0;
  for(let y=0;y<side;y++) for(let x=0;x<side;x++) {
    const edit=effective(x,y), terrain=edit?.terrain ?? data.terrain[y][x];
    const area=areaAt(x,y), city=cities.get(area)??0;
    const palette=materialSet?.paletteIndex({...edit,terrain}) ??
      defaultPalette[edit?.material??terrain] ?? 0;
    const i=(y*side+x)*4;
    bytes.set([terrain,palette,area&255,area>>8],i);
    const lower=x%2===0?y:y-1;
    const neighbors=[[x,y+1],[x,y-1],[x+1,lower+1],[x-1,lower],
      [x-1,lower+1],[x+1,lower]];
    let areaEdges=0,cityEdges=0;
    for(const [bit,[nx,ny]] of neighbors.entries()) {
      const next=areaAt(nx,ny);
      if(next!==area)areaEdges|=1<<bit;
      if((cities.get(next)??0)!==city)cityEdges|=1<<bit;
    }
    bytes.set([city,areaEdges,cityEdges,selection.has(`${x},${y}`)?1:0],page+i);
  }
  return bytes;
}
