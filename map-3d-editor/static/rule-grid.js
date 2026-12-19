// Flat-top hex coordinates in the field's affine coordinate system.
const mapWarp = [1.2768251, .019778417, -115.52029, -.00081229955, 1.1286794, -31.394957];
const hexCorners = [[2/3,0],[1/3,.5],[-1/3,.5],[-2/3,0],[-1/3,-.5],[1/3,-.5]];
const stagger = x => x % 2 === 0 ? .25 : -.25;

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
