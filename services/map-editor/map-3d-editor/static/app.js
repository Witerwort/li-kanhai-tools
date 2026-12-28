const $ = id => document.getElementById(id);
installWorkbenchTemplates();
const canvas = $('view');
const gl = canvas.getContext('webgl2', {alpha: true, antialias: true, preserveDrawingBuffer: true});
const terrainNames = ['','平地','干道','沙地','湿地','森林','密林','毒沼','低山','中山','高山','山路','浅滩','河川','大河','府','都市','关隘','港口','险山','断崖','急流','边界','不可通行','奔流'];
const colorMap={1:'#968b67',2:'#a9966b',3:'#baa97c',4:'#5b6753',5:'#52713a',6:'#385831',7:'#473c51',8:'#756857',9:'#675d50',10:'#59574f',11:'#8f856c',12:'#47646c',13:'#3a5c6a',14:'#2a5570',19:'#695e54',20:'#61554c',21:'#2f5262',22:'#3b4541',23:'#283633',24:'#295269'};
for(const [label, ids] of [['陆地',[1,2,3,4,5,6,7]],['山地',[8,9,10,11,19,20]],['水域',[12,13,14,21,24]],['特殊阻挡',[22,23]]]) {
  const group=document.createElement('optgroup');
  group.label=label;
  group.append(...ids.map(id=>new Option(`${id} · ${terrainNames[id]}`,id)));
  $('terrain').append(group);
}
let data=null, height=null, previewHeight=null, sourceImage=null, texCanvas=null, texContext=null, state={selected:null,mode:'inspect',edits:new Map(),heightStrokes:[],shiftX:-18,shiftY:8};
const selectedCells=new Set();
let previewSiteCells=null;
let editing=false;
let citySites=[], program, lineProgram, mesh, lineBuffer, texture, normalTexture, grassTexture, normalImage, grassImage, vertices, camera={x:1024,z:1024,y:100,az:0.55,el:1.08,radius:245}, pointer=null;
let nativeGround = null;
let terrainElevationTexture;
let groundFallback;
let fieldScene = null;
let waterView = null;
let fieldDecals = null;
const W={a:1.2768251,b:0.019778417,c:-115.52029,d:-0.00081229955,e:1.1286794,f:-31.394957};
const N=513, STEP=4, H=2049;
const VERTICAL_SCALE=.01;
function log(message,bad=false){
  $('latestLog').textContent=message.split('\n')[0];
  $('latestLog').classList.toggle('danger',bad);
  const history=$('log');
  const style=bad?'danger':'ok';
  if(history.firstElementChild?.textContent!==message || history.firstElementChild.className!==style){
    const entry=document.createElement('div');
    entry.textContent=message;
    entry.className=style;
    history.prepend(entry);
    while(history.childElementCount>60)history.lastElementChild.remove();
  }
  history.scrollTop=0;
}
async function api(url,body){
  const response=await fetch(url,{method:body?'POST':'GET',headers:body?{'Content-Type':'application/json'}:{},
    body:body?JSON.stringify(body):undefined});
  const payload=await response.json();
  if(!response.ok)throw Object.assign(new Error(payload.error||response.statusText),
    {code:payload.code,recovery:payload.recovery, missingBaseline:payload.missingBaseline});
  return payload;
}
const DEFAULT_PALETTE={1:0,2:2,3:1,4:7,5:4,6:17,7:8,8:5,9:14,10:6,11:3,
  12:9,13:9,14:9,19:6,20:6,21:9,22:6,23:6,24:9};
let ruleTexture;
let gridOrigin, gridAxisX, gridAxisY;
const cellEdit=(x,y)=>state.edits.get(`${x},${y}`);
const terrainAt=(x,y)=>cellEdit(x,y)?.terrain??data.terrain[y]?.[x]??0;
const areaAt=(x,y)=>cellEdit(x,y)?.area??data.area[y]?.[x]??0;
const regionById=new Map();
const cityNameById=new Map();

function center(x,y) {return gridToField(x,y+stagger(x),state.shiftX,state.shiftY,data.fieldGrid);}
function nearestTile(x,z) {
  const tile=gridCell(...fieldToGrid(x,z,state.shiftX,state.shiftY,data.fieldGrid));
  return tile.every(v=>v>=0&&v<220)?tile:null;
}
function originalHeight(x,z) {
  const ix=Math.max(0,Math.min(2048,Math.round(x)));
  const iz=Math.max(0,Math.min(2048,Math.round(z)));
  return (previewHeight||height)[iz*H+ix]*VERTICAL_SCALE;
}
function heightAt(x,z) {
  const u=Math.min(N-1,Math.max(0,x/STEP)), v=Math.min(N-1,Math.max(0,z/STEP));
  const i=Math.min(N-2,Math.floor(u)),j=Math.min(N-2,Math.floor(v));
  const a=originalHeight(i*STEP,j*STEP), b=originalHeight((i+1)*STEP,j*STEP);
  const c=originalHeight(i*STEP,(j+1)*STEP), d=originalHeight((i+1)*STEP,(j+1)*STEP);
  const dx=u-i,dz=v-j;
  return dx+dz<=1?a+(b-a)*dx+(c-a)*dz:d+(c-d)*(1-dx)+(b-d)*(1-dz);
}
function rebuildRules() {
  const shifted=(x,z)=>fieldToGrid(x,z,state.shiftX,state.shiftY,data.fieldGrid);
  gridOrigin=shifted(0,0);
  gridAxisX=shifted(1,0).map((v,i)=>v-gridOrigin[i]);
  gridAxisY=shifted(0,1).map((v,i)=>v-gridOrigin[i]);
  let marks=previewSiteCells??selectedCells;
  const gate=wallEditing && currentSite();
  if (gate?.kind===17) {
    marks=new Set();
    for(let y=0;y<220;y++)for(let x=0;x<220;x++)if(terrainAt(x,y)===17&&areaAt(x,y)===gate.id)marks.add(`${x},${y}`);
  }
  const pixels=buildRuleTexture(data,state.edits,nativeGround,DEFAULT_PALETTE,marks);
  gl.activeTexture(gl.TEXTURE15);
  gl.bindTexture(gl.TEXTURE_2D,ruleTexture);
  uploadRulePixels(pixels);
}
let previousRulePixels;
function uploadRulePixels(pixels) {
  const width=220,height=440;
  if(!previousRulePixels) {
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA8UI,width,height,0,gl.RGBA_INTEGER,gl.UNSIGNED_BYTE,pixels);
  } else {
    let left=width,right=-1,top=height,bottom=-1;
    const oldWords=new Uint32Array(previousRulePixels.buffer), words=new Uint32Array(pixels.buffer);
    for(let i=0;i<words.length;i++) {
      if(words[i]===oldWords[i])continue;
      const x=i%width,y=Math.floor(i/width);
      left=Math.min(left,x);right=Math.max(right,x);top=Math.min(top,y);bottom=Math.max(bottom,y);
    }
    if(right>=0) {
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH,width);
      gl.pixelStorei(gl.UNPACK_SKIP_PIXELS,left);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS,top);
      gl.texSubImage2D(gl.TEXTURE_2D,0,left,top,right-left+1,bottom-top+1,gl.RGBA_INTEGER,gl.UNSIGNED_BYTE,pixels);
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH,0);
      gl.pixelStorei(gl.UNPACK_SKIP_PIXELS,0);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS,0);
    }
  }
  previousRulePixels=pixels;
}
function shader(type,source){const s=gl.createShader(type);gl.shaderSource(s,source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));return s}
function link(v,f){const p=gl.createProgram();gl.attachShader(p,shader(gl.VERTEX_SHADER,v));gl.attachShader(p,shader(gl.FRAGMENT_SHADER,f));gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(p));return p}
const vs=`#version 300 es
precision highp float;layout(location=0)in vec3 aPos;layout(location=1)in vec2 aUV;layout(location=2)in vec3 aNormal;uniform mat4 uProjection,uView;out vec2 vUV,vCoord;out vec3 vWorld,vNormal;void main(){vNormal=aNormal;vUV=vec2(aUV.x,1.0-aUV.y);vCoord=aUV;vWorld=aPos;gl_Position=uProjection*uView*vec4(aPos,1.0);}`;
const fs=`#version 300 es
precision highp float;in vec2 vUV,vCoord;in vec3 vWorld,vNormal;uniform sampler2D uTexture,uNormal;uniform bool uPick;uniform float uGrassStrength,uExposure;uniform vec3 uEye;out vec4 color;
${nativeGroundShader}
${fieldDecalShader}
${ruleGridShader}
uniform float uWaterHeight;
vec3 overlay(vec3 shaded, vec2 grid, ivec2 tile, uvec4 info) {
  if(!insideRules(tile)) return shaded;
  vec3 annotated=decorateRules(shaded,grid,tile,info);
  if(uWaterMismatch) {
    bool logicalWater=info.r==12u||info.r==13u||info.r==14u||info.r==21u||info.r==24u;
    bool visualWater=vWorld.y<uWaterHeight;
    if(logicalWater!=visualWater)
      annotated=mix(annotated,logicalWater?vec3(1.0,0.29,0.15):vec3(0.0,0.68,0.9),0.56);
  }
  return annotated;
}
void main(){if(uPick){float x=floor(clamp(vCoord.x,0.0,1.0)*16384.0+0.5);float y=floor(clamp(vCoord.y,0.0,1.0)*16384.0+0.5);color=vec4(floor(x/256.0),mod(x,256.0),floor(y/256.0),mod(y,256.0))/255.0;return;}vec4 overview=texture(uTexture,vUV);vec3 c=overview.rgb;vec3 n=normalize(vNormal);vec3 normalDetail=texture(uNormal,vUV).rgb*2.0-1.0;n=normalize(n+vec3(normalDetail.x*0.12,0.0,normalDetail.y*0.12));float footprint=max(length(dFdx(vWorld.xz)),length(dFdy(vWorld.xz)));
float nearDetail=1.0-smoothstep(0.28,1.9,footprint);
vec3 sunDir=${fieldSunDirection};
vec3 worldPoint=vec3(vWorld.xz,1.0);
vec2 grid=vec2(dot(uGridX,worldPoint),dot(uGridY,worldPoint));
ivec2 tile=ruleCell(grid);
uvec4 info=ruleAt(tile,0);
if (uNativeGround) {
  vec3 world=vWorld*100.0, worldDx=dFdx(world), worldDy=dFdy(world);
  float weight=1.0-clamp((distance(vWorld,uEye)-uGroundBlend.x)/max(1.0,uGroundBlend.y),0.0,1.0);
  vec3 baseNormal=normalize(vNormal);
  if (nearDetail*weight>0.0) {
    baseNormal=normalize(mix(baseNormal,terrainNormal(vWorld.xz),nearDetail*weight));
  }
  vec3 surface=n;
  float occlusion=overview.a;
  float relief=0.5;
  vec4 reflectance=vec4(0.0);
  vec3 base=c;
  if(weight>0.0) {
    GroundSample detail=sampleGroundSurface(vCoord*2048.0,world,baseNormal,worldDx,worldDy);
    base=mix(c,detail.albedo.rgb,weight);
    surface=normalize(mix(n,detail.normal,weight));
    reflectance=detail.reflectance*weight;
    occlusion=mix(occlusion,detail.albedo.a,weight);
    relief=detail.relief;
  }
  vec3 tint=texture(uGroundExtra,vCoord).rgb;
  vec3 albedo=pow(base*tint,vec3(2.2));
  applyFieldDecals(vWorld,albedo,surface,reflectance);
  float visibility=nearDetail>0.0?mix(1.0,terrainSunVisibility(vWorld.xz,sunDir),nearDetail):1.0;
  float illumination=max(dot(surface,sunDir),0.0)*visibility;
  float ambient=(0.38+0.14*max(baseNormal.y,0.0))*mix(0.38,1.0,occlusion);
  float roughness=clamp(reflectance.a,0.15,1.0);
  vec3 halfVector=normalize(sunDir+normalize(uEye-vWorld));
  float specular=pow(max(dot(surface,halfVector),0.0),mix(80.0,4.0,roughness));
  float reliefShade=mix(1.0,mix(0.70,1.13,smoothstep(0.06,0.78,relief)),weight);
  vec3 lit=albedo*(ambient+2.4*illumination)*reliefShade
      +0.15*reflectance.rgb*specular*illumination;
  color=vec4(overlay(pow(lit*uExposure,vec3(1.0/2.2)),grid,tile,info),1.0);
  return;
}
float greenGround=smoothstep(-0.07,0.08,c.g-c.r);
vec3 broad=texture(uGroundAuxiliary,vWorld.xz/23.0).rgb;
vec3 fine=texture(uGroundAuxiliary,(vWorld.xz+vec2(15.7,9.2))/8.0).rgb;
float broadLuma=dot(broad,vec3(0.25,0.60,0.15));
float fineLuma=dot(fine,vec3(0.25,0.60,0.15));
float grain=clamp(1.0+2.6*(0.65*broadLuma+0.35*fineLuma-0.286),0.62,1.42);
float detail=uGrassStrength*nearDetail*mix(0.28,0.84,greenGround);
c*=mix(1.0,grain,detail);
float sun=max(dot(n,normalize(vec3(-0.46,0.83,0.32))),0.0);vec3 lit=pow(max(c,vec3(0.0)),vec3(2.2))*(0.76+0.38*sun)*uExposure;color=vec4(overlay(pow(lit,vec3(1.0/2.2)),grid,tile,info),1.0);}`;
const lvs=`#version 300 es
precision highp float;layout(location=0)in vec3 aPos;uniform mat4 uProjection,uView;void main(){gl_Position=uProjection*uView*vec4(aPos,1.0);}`;
const lfs=`#version 300 es
precision highp float;uniform vec4 uColor;out vec4 color;void main(){color=uColor;}`;
function perspective(fov,aspect,near,far){const f=1/Math.tan(fov/2),o=new Float32Array(16);o[0]=f/aspect;o[5]=f;o[10]=(far+near)/(near-far);o[11]=-1;o[14]=2*far*near/(near-far);return o}
function lookAt(e,t){let z=[e[0]-t[0],e[1]-t[1],e[2]-t[2]],len=Math.hypot(...z);z=z.map(v=>v/len);let x=[z[2],0,-z[0]];len=Math.hypot(...x);x=x.map(v=>v/len);let y=[z[1]*x[2]-z[2]*x[1],z[2]*x[0]-z[0]*x[2],z[0]*x[1]-z[1]*x[0]];
  return new Float32Array([x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,-(x[0]*e[0]+x[1]*e[1]+x[2]*e[2]),-(y[0]*e[0]+y[1]*e[1]+y[2]*e[2]),-(z[0]*e[0]+z[1]*e[1]+z[2]*e[2]),1])}
function updateMeshHeights(){
  for(let z=0;z<N;z++)for(let x=0;x<N;x++){
    const gx=x*STEP,gz=z*STEP,i=(z*N+x)*8;
    vertices[i+1]=heightAt(gx,gz);
    const dx=(heightAt(gx+STEP,gz)-heightAt(gx-STEP,gz))/(2*STEP);
    const dz=(heightAt(gx,gz+STEP)-heightAt(gx,gz-STEP))/(2*STEP);
    const norm=Math.hypot(dx,1,dz);
    vertices[i+5]=-dx/norm;vertices[i+6]=1/norm;vertices[i+7]=-dz/norm;
  }
}
function updateTerrainElevation() {
  if (!terrainElevationTexture) {
    terrainElevationTexture=gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D,terrainElevationTexture);
    gl.texStorage2D(gl.TEXTURE_2D,1,gl.R16F,H,H);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
  }
  gl.bindTexture(gl.TEXTURE_2D,terrainElevationTexture);
  gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,H,H,gl.RED,gl.FLOAT,previewHeight||height);
}
function createMesh(){
  vertices=new Float32Array(N*N*8);
  const indices=new Uint32Array((N-1)*(N-1)*6);
  let cursor=0;
  for(let z=0;z<N;z++)for(let x=0;x<N;x++){
    const gx=x*STEP,gz=z*STEP,i=(z*N+x)*8;
    vertices[i]=gx;vertices[i+2]=gz;vertices[i+3]=gx/2048;vertices[i+4]=gz/2048;
    if(x===N-1||z===N-1)continue;
    const a=z*N+x,b=a+1,c=a+N,d=c+1;
    for(const v of [a,c,b,b,c,d])indices[cursor++]=v;
  }
  updateMeshHeights();
  const vao=gl.createVertexArray(),vb=gl.createBuffer(),ib=gl.createBuffer();
  gl.bindVertexArray(vao);
  gl.bindBuffer(gl.ARRAY_BUFFER,vb);gl.bufferData(gl.ARRAY_BUFFER,vertices,gl.DYNAMIC_DRAW);
  for(const [attribute,width,offset] of [[0,3,0],[1,2,12],[2,3,20]]){
    gl.enableVertexAttribArray(attribute);gl.vertexAttribPointer(attribute,width,gl.FLOAT,false,32,offset);
  }
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,ib);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,indices,gl.STATIC_DRAW);
  gl.bindVertexArray(null);
  return {vao,vb,count:indices.length};
}
function sharpenTexture(){
  const anisotropy=gl.getExtension('EXT_texture_filter_anisotropic');
  if(anisotropy)gl.texParameterf(gl.TEXTURE_2D,anisotropy.TEXTURE_MAX_ANISOTROPY_EXT,
    Math.min(8,gl.getParameter(anisotropy.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
}
function init(){program=link(vs,fs);lineProgram=link(lvs,lfs);mesh=createMesh();lineBuffer=gl.createBuffer();groundFallback=createGroundFallback(gl);ruleTexture=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,ruleTexture);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);rebuildRules();texture=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,texture);gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,true);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,texCanvas);gl.generateMipmap(gl.TEXTURE_2D);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);sharpenTexture();normalTexture=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,normalTexture);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,normalImage);gl.generateMipmap(gl.TEXTURE_2D);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);sharpenTexture();grassTexture=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,grassTexture);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,grassImage);gl.generateMipmap(gl.TEXTURE_2D);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);sharpenTexture();gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.REPEAT);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.REPEAT);gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,false);gl.enable(gl.DEPTH_TEST);gl.enable(gl.BLEND);gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);jump(...initialTile())}
function resize(){const dpr=Math.min(2,window.devicePixelRatio||1),w=Math.max(1,Math.round(canvas.clientWidth*dpr)),h=Math.max(1,Math.round(canvas.clientHeight*dpr));if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;gl.viewport(0,0,w,h)}}
function hexPoints(x,y) {
  return hexCorners.map(([dx,dy])=>gridToField(x+dx,y+stagger(x)+dy,state.shiftX,state.shiftY,data.fieldGrid));
}
function waterHeight() {
  return Math.max(0,Math.min(7000,Number($('waterLevel').value)||0))*VERTICAL_SCALE;
}
let cachedWater;
function waterTriangles() {
  const level=waterHeight();
  if(cachedWater?.[1]!==level)
    cachedWater=new Float32Array([0,level,0,0,level,2048,2048,level,0,
      2048,level,0,0,level,2048,2048,level,2048]);
  return cachedWater;
}
function drawLineArray(array,projection,view,color,mode){gl.useProgram(lineProgram);gl.uniformMatrix4fv(gl.getUniformLocation(lineProgram,'uProjection'),false,projection);gl.uniformMatrix4fv(gl.getUniformLocation(lineProgram,'uView'),false,view);gl.uniform4fv(gl.getUniformLocation(lineProgram,'uColor'),color);gl.bindBuffer(gl.ARRAY_BUFFER,lineBuffer);gl.bufferData(gl.ARRAY_BUFFER,array,gl.DYNAMIC_DRAW);gl.enableVertexAttribArray(0);gl.vertexAttribPointer(0,3,gl.FLOAT,false,0,0);gl.drawArrays(mode,0,array.length/3)}
function displayCities(projection,view){
  const layer=$('siteLabels'), fragment=document.createDocumentFragment();
  const labels=camera.radius<385?data.regions:citySites;
  for(const city of labels){
    const [x,z]=center(...city.center),y=heightAt(x,z)+4;
    const tx=view[0]*x+view[4]*y+view[8]*z+view[12],
      ty=view[1]*x+view[5]*y+view[9]*z+view[13],
      tz=view[2]*x+view[6]*y+view[10]*z+view[14];
    if(tz>=-0.5)continue;
    const sx=projection[0]*tx/-tz,sy=projection[5]*ty/-tz;
    if(Math.abs(sx)>.97||Math.abs(sy)>.95)continue;
    const label=document.createElement('span');
    label.className='site-label';label.textContent=city.name;
    label.style.left=`${(sx+1)*50}%`;label.style.top=`${(1-sy)*50}%`;
    fragment.append(label);
  }
  layer.replaceChildren(fragment);
}
function draw(pick=false){if(!gl||!mesh)return;resize();if(pick)gl.disable(gl.BLEND);else gl.enable(gl.BLEND);if(pick)gl.clearColor(1,1,1,1);else gl.clearColor(.11,.12,.10,1);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);const el=Math.max(.1,Math.min(Math.PI/2-.0001,camera.el)),r=camera.radius;const eye=[camera.x+r*Math.cos(el)*Math.sin(camera.az),camera.y+r*Math.sin(el),camera.z+r*Math.cos(el)*Math.cos(camera.az)];const target=[camera.x,camera.y,camera.z];const projection=perspective(Math.PI/3,canvas.width/canvas.height,.5,6000),view=lookAt(eye,target);gl.useProgram(program);gl.uniformMatrix4fv(gl.getUniformLocation(program,'uProjection'),false,projection);gl.uniformMatrix4fv(gl.getUniformLocation(program,'uView'),false,view);gl.uniform1i(gl.getUniformLocation(program,'uPick'),pick?1:0);gl.uniform1f(gl.getUniformLocation(program,'uGrassStrength'),$('grassDetail').checked?1:0);gl.uniform1f(gl.getUniformLocation(program,'uExposure'),+$('exposure').value);gl.activeTexture(gl.TEXTURE0);gl.bindTexture(gl.TEXTURE_2D,texture);gl.uniform1i(gl.getUniformLocation(program,'uTexture'),0);gl.activeTexture(gl.TEXTURE1);gl.bindTexture(gl.TEXTURE_2D,normalTexture);gl.uniform1i(gl.getUniformLocation(program,'uNormal'),1);gl.activeTexture(gl.TEXTURE2);gl.bindTexture(gl.TEXTURE_2D,grassTexture);gl.uniform1i(gl.getUniformLocation(program,'uGroundAuxiliary'),2);
  const territory=Number($('territoryMode').value);
  const selected=state.selected?areaAt(...state.selected):0;
  gl.activeTexture(gl.TEXTURE15);
  gl.bindTexture(gl.TEXTURE_2D,ruleTexture);
  gl.uniform1i(gl.getUniformLocation(program,'uRules'),15);
  gl.uniform3f(gl.getUniformLocation(program,'uGridX'),gridAxisX[0],gridAxisY[0],gridOrigin[0]);
  gl.uniform3f(gl.getUniformLocation(program,'uGridY'),gridAxisX[1],gridAxisY[1],gridOrigin[1]);
  gl.uniform1f(gl.getUniformLocation(program,'uWaterHeight'),waterHeight());
  gl.uniform1i(gl.getUniformLocation(program,'uTerritoryMode'),territory);
  gl.uniform1i(gl.getUniformLocation(program,'uTerritoryFill'),$('territoryFill').checked?1:0);
  gl.uniform1i(gl.getUniformLocation(program,'uRuleGrid'),$('gridVisible').checked?1:0);
  gl.uniform1i(gl.getUniformLocation(program,'uWaterMismatch'),$('waterMismatch').checked?1:0);
  gl.uniform2iv(gl.getUniformLocation(program,'uSelectedTile'),state.selected??[-1,-1]);
  gl.uniform1i(gl.getUniformLocation(program,'uSelectedArea'),selected);
  gl.uniform1i(gl.getUniformLocation(program,'uSelectedCity'),regionById.get(selected)?.city??0);
  const useNative = nativeGround && $('grassDetail').checked && !pick;
  gl.uniform1i(gl.getUniformLocation(program,'uNativeGround'),useNative?1:0);
  if (useNative) {
    gl.activeTexture(gl.TEXTURE2);
    gl.bindTexture(gl.TEXTURE_2D,terrainElevationTexture);
  }
  gl.uniform3fv(gl.getUniformLocation(program,'uEye'),eye);
  for (const [index, sampler] of ['uGroundControl','uGroundAlbedo','uGroundNormal','uGroundReflectance','uGroundPaint','uGroundExtra'].entries()) {
    gl.uniform1i(gl.getUniformLocation(program,sampler),index+3);
  }
  (useNative?nativeGround:groundFallback).bind(program);
  const useDecals=useNative && fieldDecals && $('decalVisible').checked;
  gl.uniform1i(gl.getUniformLocation(program,'uFieldDecals'),useDecals?1:0);
  for (const [index,sampler] of ['uDecalLookup','uDecalInfo','uDecalAlbedo','uDecalNormal',
    'uDecalReflectance','uDecalGloss'].entries()) {
    gl.uniform1i(gl.getUniformLocation(program,sampler),index+9);
  }
  if(useDecals) fieldDecals.bind();
  else groundFallback.bindDecals();
  gl.bindVertexArray(mesh.vao);gl.drawElements(gl.TRIANGLES,mesh.count,gl.UNSIGNED_INT,0);gl.bindVertexArray(null);
  if (!pick && fieldScene) {
    fieldScene.draw(projection,view,camera,{
      facilities:$('facilityVisible').checked,
      props:$('propVisible').checked,
      plants:$('plantVisible').checked
    },{
      heightAt,
      vertical:VERTICAL_SCALE,
      cleanRocks:$('clearRocks').checked,
      cleanPlants:$('clearPlants').checked,
      classAt(x,z) {
        const tile=nearestTile(x,z);
        if(!tile)return undefined;
        const [tx,ty]=tile, terrain=cellEdit(tx,ty)?.terrain;
        return terrain!==data.terrain[ty][tx]?terrain:undefined;
      },
      changedHeight(x,z) {
        const i=Math.max(0,Math.min(2048,Math.round(z)))*H+Math.max(0,Math.min(2048,Math.round(x)));
        return (previewHeight[i]-height[i])*VERTICAL_SCALE;
      }
    },+$('exposure').value);
  }
  if(!pick && $('waterVisible').checked) {
    const water=waterTriangles();
    gl.depthMask(false);
    if(waterView) waterView.draw(water,projection,view,eye,+$('exposure').value);
    else drawLineArray(water,projection,view,[.19,.20,.13,.86],gl.TRIANGLES);
    gl.depthMask(true);
  }
  if(!pick){drawWorkbenchLayers(projection,view);displayCities(projection,view);}
  $('cameraPill').textContent=`缩放 ${Math.round(245/camera.radius*100)}%`}
function pickPoint(clientX,clientY) {
  if(!mesh)return null;
  const rect=canvas.getBoundingClientRect();
  if(rect.width<=0||rect.height<=0||clientX<rect.left||clientX>=rect.right||clientY<rect.top||clientY>=rect.bottom)return null;
  const width=canvas.width,height=canvas.height;
  const px=Math.floor((clientX-rect.left)*width/rect.width)+.5;
  const py=Math.floor((clientY-rect.top)*height/rect.height)+.5;
  const u=(2*px/width-1)*Math.tan(Math.PI/6)*width/height;
  const v=(1-2*py/height)*Math.tan(Math.PI/6);
  const az=camera.az,el=Math.max(.1,Math.min(Math.PI/2-.0001,camera.el));
  const sinA=Math.sin(az),cosA=Math.cos(az),sinE=Math.sin(el),cosE=Math.cos(el);
  return traceHeightMesh(
    [camera.x+camera.radius*cosE*sinA,camera.y+camera.radius*sinE,camera.z+camera.radius*cosE*cosA],
    [-cosE*sinA+u*cosA-v*sinE*sinA,-sinE+v*cosE,-cosE*cosA-u*sinA-v*sinE*cosA],
    vertices,N,STEP);
}
async function choose(x,y) {
  state.selected=[x,y];
  $('selected').textContent=`${x}, ${y}`;
  $('jumpX').value=x;
  $('jumpY').value=y;
  const region=regionById.get(areaAt(x,y));
  const current=terrainAt(x,y);
  if(region?.center[0]===x && region.center[1]===y) {
    $('siteChoice').value=region.id;
    showSiteLinks();
    markTreeSelection(region.id);
  } else if(state.mode!=='site') {
    void showRelationship(region);
  }
  const city=cityNameById.get(region?.city)??region?.city??'—';
  $('tileInfo').textContent=`${terrainNames[current]??current} · 府域 ${region?.name??'无'} · 都市圈 ${city}`;
  const [px,pz]=center(x,y);
  const ix=Math.round(px), iz=Math.round(pz);
  if(ix>=0 && iz>=0 && ix<H && iz<H) {
    const sample=(iz*H+ix)*3;
    const edit=cellEdit(x,y);
    const painted=edit&&nativeGround?.paletteIndex(edit);
    const material=painted??nativeGround?.originalControl[sample];
    const secondary=painted==null?nativeGround?.originalControl[sample+1]:255;
    const weight=nativeGround?.originalControl[sample+2]??0;
    const note=document.createElement('small');
    const label=material==null?'':` · 地表材质 ${nativeGround.materialLabels[material]??material}`;
    const blend=secondary!=null&&secondary!==255&&secondary!==material&&weight>0
      ?` + ${nativeGround.materialLabels[secondary]} ${Math.round(weight/2.55)}%`:'';
    note.textContent=`高度 ${(heightAt(px,pz)/VERTICAL_SCALE).toFixed(1)}${label}${blend}`;
    $('tileInfo').append(document.createElement('br'),note);
  }
  $('cityAssignment').hidden=!region || region.kind!==15;
  $('territoryTools').style.display=region?.kind===15?'block':'none';
  if(region)$('regionCity').value=region.city;
  if(state.mode!=='area')$('area').value=areaAt(x,y);
  if(state.mode!=='terrain')$('terrain').value=current;
  $('delta').value=cellEdit(x,y)?.heightDelta??0;
  draw();
  try {
    const original=await api(`/api/tile/${x}/${y}`);
    if(state.selected[0]!==x || state.selected[1]!==y)return;
    if(original.terrain!==original.mapexTerrain || original.sharedTerrain!==original.mapexTerrain
      || original.area!==original.mapexArea || original.sharedArea!==original.mapexArea) {
      const note=document.createElement('small');
      note.textContent=`源文件存在差异 · Map ${original.terrain}/${original.area} · MapEx ${original.mapexTerrain}/${original.mapexArea} · 剧本 ${original.sharedTerrain}/${original.sharedArea}`;
      $('tileInfo').append(document.createElement('br'),note);
    }
  } catch(error) {log(error.message,true);}
}
function initialTile(){
  if(data?.regions.length===18){
    const cities=data.regions.filter(r=>r.kind===16);
    if(cities.length===2)return cities[0].center.map((v,i)=>Math.round((v+cities[1].center[i])/2));
  }
  return [140,63];
}
function jump(x,y){x=Math.max(0,Math.min(219,x));y=Math.max(0,Math.min(219,y));const p=center(x,y);camera.x=p[0];camera.z=p[1];camera.y=heightAt(p[0],p[1])+10;choose(x,y)}
function applyStrokePreview(stroke){
  const {radius,amount,operation}=stroke;
  if(operation==='ramp'){
    const [[ax,ay],[bx,by]]=stroke.points, dx=bx-ax,dy=by-ay;
    const x0=Math.max(0,Math.floor(Math.min(ax,bx)-radius)),x1=Math.min(2048,Math.ceil(Math.max(ax,bx)+radius));
    const y0=Math.max(0,Math.floor(Math.min(ay,by)-radius)),y1=Math.min(2048,Math.ceil(Math.max(ay,by)+radius));
    for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++){
      const t=Math.max(0,Math.min(1,((x-ax)*dx+(y-ay)*dy)/(dx*dx+dy*dy)));
      const blend=Math.max(0,1-Math.hypot(x-ax-t*dx,y-ay-t*dy)/radius),i=y*H+x;
      const target=stroke.startHeight+(stroke.endHeight-stroke.startHeight)*t;
      previewHeight[i]+=(target-previewHeight[i])*blend*blend*(3-2*blend)*amount;
    }
    return;
  }
  const before=operation==='smooth'?previewHeight.slice():null;for(const [px,py] of stroke.points){const x0=Math.max(0,Math.floor(px-radius-2)),x1=Math.min(2048,Math.ceil(px+radius+2)),y0=Math.max(0,Math.floor(py-radius-2)),y1=Math.min(2048,Math.ceil(py+radius+2));
  for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++){const t=Math.max(0,1-Math.hypot(x-px,y-py)/radius),weight=t*t*(3-2*t),i=y*H+x;if(!weight)continue;
    if(stroke.operation==='smooth'){let sum=0,count=0;for(let oy=-2;oy<=2;oy++)for(let ox=-2;ox<=2;ox++){const sx=Math.max(0,Math.min(2048,x+ox)),sy=Math.max(0,Math.min(2048,y+oy));sum+=before[sy*H+sx];count++}previewHeight[i]+=((sum/count)-previewHeight[i])*weight*amount}
    else {
      let delta=amount;
      if(operation==='flatten'||operation==='minimum'){
        delta=(stroke.target-previewHeight[i])*amount;
        if(operation==='minimum')delta=Math.max(0,delta);
      }
      previewHeight[i]=Math.max(0,Math.min(data.heightLimit??65535,previewHeight[i]+weight*delta));
    }}}}
function uploadHeightPreview(){
  updateMeshHeights();
  updateTerrainElevation();
  waterView?.updateTerrain(vertices,N);
  gl.bindBuffer(gl.ARRAY_BUFFER,mesh.vb);
  gl.bufferSubData(gl.ARRAY_BUFFER,0,vertices);
}
let fallbackPaint=new Map();
let fallbackPatch=null;
function refreshFallbackPaint(){
  const current=new Map();
  for(const edit of state.edits.values()){
    const palette=nativeGround?.paletteIndex(edit), rgb=nativeGround?.materialColors[palette];
    const color=rgb?`rgb(${rgb.slice(0,3).join(' ')})`:colorMap[edit.material??edit.terrain];
    if(!color)continue;
    const corners=hexPoints(edit.x,edit.y).map(point=>point.map(value=>2*value));
    current.set(`${edit.x},${edit.y}`,{color,corners,key:JSON.stringify([color,corners])});
  }
  const size=texCanvas.width;
  let left=size,top=size,right=0,bottom=0;
  for(const key of new Set([...current.keys(),...fallbackPaint.keys()])){
    const a=current.get(key),b=fallbackPaint.get(key);
    if(a?.key===b?.key)continue;
    for(const item of [a,b])for(const [x,y] of item?.corners??[]){
      left=Math.min(left,Math.floor(x)-1);right=Math.max(right,Math.ceil(x)+1);
      top=Math.min(top,Math.floor(y)-1);bottom=Math.max(bottom,Math.ceil(y)+1);
    }
  }
  fallbackPaint=current;
  left=Math.max(0,left);top=Math.max(0,top);right=Math.min(size,right);bottom=Math.min(size,bottom);
  if(left>=right||top>=bottom)return;
  const w=right-left,h=bottom-top;
  texContext.save();
  texContext.beginPath();texContext.rect(left,top,w,h);texContext.clip();
  texContext.drawImage(sourceImage,left,top,w,h,left,top,w,h);
  texContext.globalAlpha=.6;
  for(const {color,corners} of current.values()){
    texContext.fillStyle=color;
    texContext.beginPath();
    for(let i=0;i<corners.length;i++){
      const [x,y]=corners[i];i?texContext.lineTo(x,y):texContext.moveTo(x,y);
    }
    texContext.closePath();texContext.fill();
  }
  texContext.restore();
  fallbackPatch??=document.createElement('canvas');
  fallbackPatch.width=w;fallbackPatch.height=h;
  fallbackPatch.getContext('2d').drawImage(texCanvas,left,top,w,h,0,0,w,h);
  gl.activeTexture(gl.TEXTURE0);gl.bindTexture(gl.TEXTURE_2D,texture);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);
  gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,true);
  gl.texSubImage2D(gl.TEXTURE_2D,0,left,size-bottom,gl.RGBA,gl.UNSIGNED_BYTE,fallbackPatch);
  gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,false);
}
function refreshPreview(){
  if(!mesh)return;
  updateNativePaint();
  previewHeight=height.slice();
  for(const edit of state.edits.values()){
    if(!edit.heightDelta)continue;
    const p=center(edit.x,edit.y);
    for(let z=Math.max(0,Math.floor(p[1]-18));z<=Math.min(2048,Math.ceil(p[1]+18));z++)
      for(let x=Math.max(0,Math.floor(p[0]-18));x<=Math.min(2048,Math.ceil(p[0]+18));x++){
        const weight=Math.max(0,1-Math.hypot(x-p[0],z-p[1])/17);
        previewHeight[z*H+x]+=edit.heightDelta*weight*weight;
      }
  }
  for(const stroke of state.heightStrokes)applyStrokePreview(stroke);
  rebuildRules();
  uploadHeightPreview();
  refreshFallbackPaint();
  filterDecalPreview();
  $('count').textContent=state.edits.size;
  $('strokeCount').textContent=state.heightStrokes.length;
  $('siteCount').textContent=state.siteChanges??0;
  $('editList').textContent=[...state.edits.values()].slice(-15).reverse()
    .map(edit=>`(${edit.x}, ${edit.y}) ${terrainNames[edit.terrain]??''} ${edit.area!=null?`地区 ${edit.area}`:''}`).join(' · ') || '暂无格子修改';
  draw();
}
function filterDecalPreview(){
  fieldDecals?.filterPlacements($('clearDecals').checked?(x,z)=>{
    const point=nearestTile(x,z);
    if(!point)return false;
    const [tx,ty]=point, terrain=cellEdit(tx,ty)?.terrain;
    return terrain!=null&&terrain!==data.terrain[ty][tx];
  }:null);
}
const tileModes=new Set(['terrain','material','area']);
function recordHeightSample(brush,point) {
  if(!point||brush.points.length>=10000)return;
  brush.points.push(point);
  applyStrokePreview({...brush.stroke,points:[point]});
  uploadHeightPreview();
  draw();
}
function collectBrushPoint(e){
  const p=pickPoint(e.clientX,e.clientY);
  if(!p||!pointer)return;
  const value=tileModes.has(pointer.mode)?nearestTile(...p):p;
  if(!value)return;
  const key=value.map(v=>Math.round(v)).join(',');
  if(pointer.lastKey===key)return;
  pointer.lastKey=key;
  if(pointer.stroke) {
    pointer.anchor=value;
    recordHeightSample(pointer,value);
  } else if(pointer.points.length<1000) pointer.points.push(value);
}
function updateBatch() {
  $('applyBatch').textContent=`应用（${selectedCells.size} 格）`;
  $('applyBatch').disabled=!selectedCells.size;
  rebuildRules();
  draw();
}
async function finishBrush(points,mode,stroke=null,applyBatch=false){
  if(!points.length||editing)return;
  editing=true;
  try{
    if(tileModes.has(mode)){
      const fill=brushKind.endsWith('-fill')&&!applyBatch;
      const batch=!fill&&mode!=='material'&&$('batchMode').checked;
      if(batch&&!applyBatch){
        const keys=new Set(points.map(point=>point.join(',')));
        if(keys.size===1&&selectedCells.has([...keys][0])) selectedCells.delete([...keys][0]);
        else for(const key of keys) if(selectedCells.size<1000) selectedCells.add(key);
        updateBatch();
        return;
      }
      const usePalette=mode==='material' && nativeGround;
      const kind=usePalette?'palette':mode;
      const picker=usePalette?'nativeMaterial':mode==='area'?'area':'terrain';
      const result=await api('/api/paint',{points:fill?points.slice(0,1):points,
        radius:applyBatch||fill?0:+$('tileRadius').value,kind,value:+$(picker).value,batch:applyBatch,
        fill,limit:+$('fillLimit').value,linkedHeight:$('linkWater').checked,waterLevel:+$('waterLevel').value,
        shiftX:state.shiftX,shiftY:state.shiftY});
      for(const edit of result.edits)state.edits.set(`${edit.x},${edit.y}`,edit);
      state.heightStrokes=result.heightStrokes;
      setHistory(result.history);
      if(applyBatch){selectedCells.clear();updateBatch();}
      log(`已暂存 ${result.edits.length} 格，保护 ${result.skipped_special} 个设施中心格`);
    } else {
      const strength=Math.max(0,Math.min(500,+$('heightAmount').value));
      const params=stroke??{radius:+$('heightRadius').value,amount:Math.min(1,strength/100),operation:'smooth'};
      const result=await api('/api/height-stroke',{points,...params});
      state.heightStrokes.push(result.stroke);
      setHistory(result.history);
      log(`已暂存一次笔触，${points.length} 个采样点`);
    }
    refreshPreview();
    noteWorkbenchEdit();
    renderMapTree();
    const last=points.at(-1),tile=tileModes.has(mode)?last:nearestTile(...last);
    if(tile)await choose(...tile);
  }catch(e){refreshPreview();log(e.message,true)}
  finally{editing=false;}
}
function groundPoint(clientX,clientY){
  const rect=canvas.getBoundingClientRect();
  const u=(2*(clientX-rect.left)/rect.width-1)*Math.tan(Math.PI/6)*rect.width/rect.height;
  const v=(1-2*(clientY-rect.top)/rect.height)*Math.tan(Math.PI/6);
  const az=camera.az,el=Math.max(.1,Math.min(Math.PI/2-.0001,camera.el));
  const sinA=Math.sin(az),cosA=Math.cos(az),sinE=Math.sin(el),cosE=Math.cos(el);
  const rayY=-sinE+v*cosE;
  if(rayY>=-.12)return null;
  const distance=-camera.radius*sinE/rayY;
  return [camera.x+camera.radius*cosE*sinA+distance*(-cosE*sinA+u*cosA-v*sinE*sinA),
          camera.z+camera.radius*cosE*cosA+distance*(-cosE*cosA-u*sinA-v*sinE*cosA)];
}
function dragMap(fromX,fromY,toX,toY){
  const a=groundPoint(fromX,fromY),b=groundPoint(toX,toY);
  if(a&&b){camera.x+=a[0]-b[0];camera.z+=a[1]-b[1];}
  else{
    const scale=2*camera.radius*Math.tan(Math.PI/6)/canvas.clientHeight;
    const right=(fromX-toX)*scale,forward=(toY-fromY)*scale;
    camera.x+=right*Math.cos(camera.az)-forward*Math.sin(camera.az);
    camera.z-=right*Math.sin(camera.az)+forward*Math.cos(camera.az);
  }
}
canvas.addEventListener('contextmenu',e=>e.preventDefault());
canvas.addEventListener('pointerdown',e=>{
  if(!mesh||pointer||editing||e.button>2)return;
  const box=brushKind==='box'||brushKind==='lasso';
  const action=e.button===1?'orbit':spacePan?'pan':wallEditing?'wall':e.button===2?'pan':
    box?brushKind:e.shiftKey?'orbit':e.altKey?'sample':brushKind.endsWith('-fill')?'fill':
    state.mode==='ramp'?'ramp':pairEditing?'pair':['inspect','site'].includes(state.mode)?'pan':'paint';
  pointer={id:e.pointerId,x:e.clientX,y:e.clientY,lastX:e.clientX,lastY:e.clientY,action,
    mode:state.mode,button:e.button,moved:false,points:[],lastKey:'',screen:[[e.clientX,e.clientY]],
    erase:e.button===2||e.shiftKey};
  canvas.setPointerCapture(e.pointerId);
  canvas.classList.toggle('panning',action==='pan');
  if(action==='paint'){
    const brush=pointer;
    if(['raise','lower'].includes(brush.mode)){
      const amount=Math.max(0,Math.min(500,+$('heightAmount').value));
      brush.stroke={radius:+$('heightRadius').value,amount:brush.mode==='lower'?-amount:amount,operation:'height'};
      brush.timer=setInterval(()=>recordHeightSample(brush,brush.anchor),200);
    } else if(brush.mode==='flatten') {
      const point=pickPoint(e.clientX,e.clientY);
      if(point)brush.stroke={radius:+$('heightRadius').value,amount:Math.min(1,+$('heightAmount').value/100),operation:'flatten',
        target:$('flattenMode').value==='fixed'?+$('targetHeight').value:heightAt(...point)/VERTICAL_SCALE};
    }
    collectBrushPoint(e);
  }
});
canvas.addEventListener('pointermove',e=>{
  reportHover(e);
  const rect=canvas.getBoundingClientRect(),cursor=$('brushCursor');
  const paint=!['inspect','site'].includes(state.mode)&&(!pointer||pointer.action==='paint');
  cursor.style.display=paint?'block':'none';
  if(paint){
    const radius=['terrain','material','area'].includes(state.mode)?(+$('tileRadius').value+.5)*8:+$('heightRadius').value;
    const diameter=Math.max(12,2*radius*rect.height/(2*camera.radius*Math.tan(Math.PI/6)));
    cursor.style.width=cursor.style.height=`${diameter}px`;
    cursor.style.left=`${e.clientX-rect.left-diameter/2}px`;
    cursor.style.top=`${e.clientY-rect.top-diameter/2}px`;
  }
  if(!pointer||e.pointerId!==pointer.id)return;
  if(Math.hypot(e.clientX-pointer.x,e.clientY-pointer.y)>3)pointer.moved=true;
  if(!pointer.moved)return;
  const dx=e.clientX-pointer.lastX,dy=e.clientY-pointer.lastY;
  if(pointer.action==='pan'){dragMap(pointer.lastX,pointer.lastY,e.clientX,e.clientY);draw();}
  else if(pointer.action==='box'){
    const box=$('areaBox');
    box.hidden=false;
    box.style.left=`${Math.min(pointer.x,e.clientX)-rect.left}px`;
    box.style.top=`${Math.min(pointer.y,e.clientY)-rect.top}px`;
    box.style.width=`${Math.abs(pointer.x-e.clientX)}px`;
    box.style.height=`${Math.abs(pointer.y-e.clientY)}px`;
  }
  else if(pointer.action==='lasso') {
    if(Math.hypot(dx,dy)>=4&&pointer.screen.length<800)pointer.screen.push([e.clientX,e.clientY]);
    const svg=$('selectionOutline');
    svg.hidden=false;
    svg.setAttribute('viewBox',`0 0 ${rect.width} ${rect.height}`);
    $('selectionPolyline').setAttribute('points',pointer.screen.map(([x,y])=>`${x-rect.left},${y-rect.top}`).join(' '));
  }
  else if(pointer.action==='orbit'){camera.az-=dx*.008;camera.el=Math.max(.22,Math.min(1.5,camera.el+dy*.006));draw();}
  else if(Math.hypot(dx,dy)>=3)collectBrushPoint(e);
  pointer.lastX=e.clientX;pointer.lastY=e.clientY;
});
canvas.addEventListener('pointerleave',()=>{$('brushCursor').style.display='none';clearHover();});
canvas.addEventListener('lostpointercapture',e=>{
  $('areaBox').hidden=true;
  $('selectionOutline').hidden=true;
  if(pointer?.id===e.pointerId){
    clearInterval(pointer.timer);
    const restore=pointer.stroke;
    pointer=null;
    if(restore)refreshPreview();
  }
  canvas.classList.remove('panning');
  $('areaBox').hidden=true;
});
function cancelBrush() {
  if(!pointer)return;
  clearInterval(pointer.timer);
  const id=pointer.id;
  pointer=null;
  if(canvas.hasPointerCapture(id))canvas.releasePointerCapture(id);
  canvas.classList.remove('panning');
  $('areaBox').hidden=true;
  $('selectionOutline').hidden=true;
  refreshPreview();
}
canvas.addEventListener('pointercancel',cancelBrush);
window.addEventListener('blur',cancelBrush);
canvas.addEventListener('pointerup',async e=>{
  if(pointer?.id!==e.pointerId)return;
  if(pointer.action==='paint')collectBrushPoint(e);
  const completed=pointer;
  clearInterval(completed.timer);
  pointer=null;
  canvas.classList.remove('panning');
  if(completed.action==='paint')await finishBrush(completed.points,completed.mode,completed.stroke);
  else if(completed.action==='box'||completed.action==='lasso'){
    $('areaBox').hidden=$('selectionOutline').hidden=true;
    if(!completed.moved)return;
    const polygon=completed.action==='lasso'?[...completed.screen,[e.clientX,e.clientY]]:
      [[completed.x,completed.y],[e.clientX,completed.y],[e.clientX,e.clientY],[completed.x,e.clientY]];
    if(polygon.length>=3)pickScreenArea(polygon,e);
  }
  else if(!completed.moved && ['sample','fill','wall','pair','ramp'].includes(completed.action)){
    const p=pickPoint(e.clientX,e.clientY),tile=p&&nearestTile(...p);
    if(!tile)return;
    if(completed.action==='sample')sampleWorkbench(p,tile);
    if(completed.action==='fill')await finishBrush([tile],completed.mode);
    if(completed.action==='wall') {
      const site=currentSite();
      if(site?.kind===17)await editSite({action:'wall',id:site.id,point:tile,enabled:!completed.erase});
    }
    if(completed.action==='pair')await pickCityPair(tile);
    if(completed.action==='ramp')await pickRamp(p,tile);
  }
  else if(!completed.moved&&completed.button===0){
    const p=pickPoint(e.clientX,e.clientY),tile=p&&nearestTile(...p);
    if(tile){
      await choose(...tile);
    }
  }
});
canvas.addEventListener('wheel',e=>{
  if(!mesh)return;
  e.preventDefault();
  const from=groundPoint(e.clientX,e.clientY);
  const delta=e.deltaY*(e.deltaMode===1?16:e.deltaMode===2?240:1);
  camera.radius=Math.max(24,Math.min(2950,camera.radius*Math.exp(delta*.001)));
  const to=groundPoint(e.clientX,e.clientY);
  if(from&&to){camera.x+=from[0]-to[0];camera.z+=from[1]-to[1];}
  draw();
  reportHover(e);
},{passive:false});
window.addEventListener('resize',()=>draw());
new ResizeObserver(()=>draw()).observe(canvas.parentElement);
const modeHints={inspect:'查看：左键拖动平移，单击选格',terrain:'地形＋贴图：左键绘制',material:'仅贴图：左键绘制',area:'府域：左键绘制',raise:'抬高：按住左键持续抬高',lower:'降低：按住左键持续降低',smooth:'平滑：左键绘制',site:'据点：单击选格，右侧选择操作'};
$('detailView').onclick=()=>{camera.radius=92;camera.el=.85;jump(...(state.selected??initialTile()));};
$('overview').onclick=()=>{camera.radius=2600;camera.el=1.48;camera.az=0;camera.x=1024;camera.z=1024;camera.y=heightAt(1024,1024);draw();};
$('applyBatch').onclick=()=>finishBrush([...selectedCells].map(key=>key.split(',').map(Number)),state.mode,null,true);
$('clearBatch').onclick=()=>{selectedCells.clear();updateBatch();};
$('batchMode').onchange=()=>{if(!$('batchMode').checked)$('clearBatch').click();};
$('boxAreas').onchange=()=>{if($('boxAreas').checked)$('batchMode').checked=true;};

function currentSite() {return regionById.get(+$('siteChoice').value);}
let relationshipGeneration=0;
async function showRelationship(site) {
  const generation=++relationshipGeneration;
  const box=$('siteRelationship'), list=$('pairItems');
  box.hidden=site?.kind!==16 && site?.kind!==15;
  list.replaceChildren();
  if(box.hidden)return;
  const city=site.kind===16;
  $('pairTitle').textContent=`${site.name}的${city?'城市对':'府相邻对'}`;
  list.textContent='正在读取…';
  try {
    const peers=city
      ?(data.cityLinks?.[site.city]??[]).map(id=>citySites.find(row=>row.city===id))
      :(await api(`/api/region-links/${site.id}`)).links.map(id=>regionById.get(id));
    if(generation!==relationshipGeneration)return;
    const buttons=peers.filter(Boolean).map(row=>{
      const button=document.createElement('button');
      button.type='button';
      button.textContent=row.name;
      button.onclick=()=>jump(...row.center);
      return button;
    });
    list.replaceChildren(...buttons);
    if(!buttons.length)list.textContent='暂无连接';
  } catch(error) {
    if(generation===relationshipGeneration)list.textContent=error.message;
  }
}
function showSiteLinks() {
  const site=currentSite();
  const isCity=site?.kind===16;
  $('linkSite').disabled=!isCity;
  $('unlinkSite').disabled=!isCity;
  $('fillPrefectures').disabled=!isCity;
  $('applySiteIncome').disabled=!site || ![15,16].includes(site.kind);
  const income=site?.income;
  const total=isCity?data.regions.filter(row=>row.city===site.city && [15,16].includes(row.kind))
    .reduce((sum,row)=>sum.map((amount,i)=>amount+(row.income?.[i]??0)),[0,0,0]):null;
  $('incomeSummary').textContent=income?`当前金钱 ${income[0]} · 粮食 ${income[1]} · 募兵 ${income[2]}`
    +(total?`。全圈合计 ${total.join(' / ')}`:''):'请选择府或都市';
  $('cascadeOption').hidden=!isCity;
  if(!isCity)$('deletePrefectures').checked=false;
  $('siteLinks').textContent=isCity?((data.cityLinks?.[site.city]??[])
    .filter(id=>cityNameById.has(id)).map(id=>cityNameById.get(id)).join('、')||'暂无都市连接'):'请选择都市以编辑城市对';
  void showRelationship(site);
  refreshDeleteRecipients();
  updateSiteTools();
}
let chosenSiteIds=new Set();
function refreshDeleteRecipients() {
  const focus=currentSite();
  const fill=(picker,ids)=>{
    const previous=picker.value;
    const sources=ids.map(id=>regionById.get(id)).filter(Boolean);
    const excludedCities=new Set(sources.filter(row=>row.kind===16).map(row=>row.city));
    const excludedSites=new Set(ids);
    const distance=row=>Math.min(...sources.map(source=>
      (row.center[0]-source.center[0])**2+(row.center[1]-source.center[1])**2));
    const eligible=sources.length?data.regions.filter(row=>[15,16].includes(row.kind)
      && !excludedSites.has(row.id) && !excludedCities.has(row.city) && cityNameById.has(row.city)):[];
    eligible.sort((a,b)=>distance(a)-distance(b)||a.id-b.id);
    picker.replaceChildren(...eligible.map(row=>new Option(
      `${row.name}（${cityNameById.get(row.city)}都市圈）`,String(row.id))));
    if(eligible.some(row=>String(row.id)===previous))picker.value=previous;
    if(!eligible.length){
      picker.append(new Option(sources.length?'没有可接收的府域':'请先选中待删除据点',''));
      picker.disabled=true;
    } else picker.disabled=false;
  };
  fill($('siteReplacement'),focus?[focus.id]:[]);
  fill($('batchReplacement'),[...chosenSiteIds]);
  updateDeleteRecipientHint();
}
function updateDeleteRecipientHint() {
  const recipient=regionById.get(+$('siteReplacement').value);
  $('deleteRecipientHint').textContent=recipient
    ?`接收都市圈自动设为${cityNameById.get(recipient.city)}。`
    :'请保留至少一个可接收的府域。';
}
function refreshSiteBatch() {
  const search=$('siteFilter').value.trim().toLowerCase();
  const list=$('batchSiteChoice');
  list.replaceChildren(...data.regions.filter(row=>{
    return `${row.name} ${row.id} ${cityNameById.get(row.city)??''}`.toLowerCase().includes(search);
  }).map(row=>{
    const label=`${terrainNames[row.kind]} · ${row.name} · ${cityNameById.get(row.city)??''}`;
    const item=new Option(label,row.id);
    item.selected=chosenSiteIds.has(row.id);
    return item;
  }));
}
function applyLayout(payload,redraw=true,markDirty=true) {
  if('fieldGrid' in payload)data.fieldGrid=payload.fieldGrid;
  if('legacyAlignment' in payload) {
    state.legacyAlignment=payload.legacyAlignment;
    $('legacyAlignmentNotice').hidden=!payload.legacyAlignment;
  }
  if(payload.heightStrokes)state.heightStrokes=payload.heightStrokes;
  if(payload.changedSites)state.changedSites=payload.changedSites;
  setHistory(payload.history);
  state.edits=new Map(payload.edits.map(edit=>[`${edit.x},${edit.y}`,edit]));
  state.siteChanges=payload.siteChanges??0;
  state.layoutOnly=Boolean(payload.layoutOnly);
  data.regions=payload.regions;
  data.cityLinks=payload.cityLinks;
  citySites=data.regions.filter(row=>row.kind===16);
  $('siteCapacity').textContent=`都市 ${citySites.length}/51 · 关隘 ${data.regions.filter(row=>row.kind===17).length}/10 · 府域 ${data.regions.length}/500`;
  $('originalSource').textContent=data.originalSnapshot&&data.originalSnapshot!==data.game
    ?`原始副本已保存于 ${data.originalSnapshot}`:'重置将恢复本次打开时的原始地图。';
  regionById.clear();cityNameById.clear();
  for(const row of data.regions)regionById.set(row.id,row);
  for(const row of citySites)cityNameById.set(row.city,row.name);
  chosenSiteIds=new Set([...chosenSiteIds].filter(id=>regionById.has(id)));
  refreshSiteBatch();
  const replace=(id,values,label,key)=>{
    const picker=$(id),before=picker.value;
    picker.replaceChildren(...values.map(row=>new Option(label(row),key(row))));
    if([...picker.options].some(option=>option.value===before))picker.value=before;
  };
  const regionLabel=row=>`${terrainNames[row.kind]} · ${row.name}（${row.id}）`;
  replace('siteChoice',data.regions,regionLabel,row=>row.id);
  replace('area',[{id:0,kind:0,name:'无地区'},...data.regions],regionLabel,row=>row.id);
  for(const id of ['regionCity','siteCity','sitePair','deleteCity']) {
    replace(id,citySites,row=>row.name,row=>row.city);
  }
  $('exportBtn').disabled=state.layoutOnly;
  $('saveGame').disabled=state.layoutOnly;
  $('exportBtn').title=state.layoutOnly?'据点结构修改请使用「导出地图设计」':'';
  showSiteLinks();
  fieldScene?.updateFacilities(data,state.edits);
  renderMapTree();
  if(redraw)refreshPreview();
  if(redraw&&markDirty)noteWorkbenchEdit();
}

async function editSite(body) {
  if(editing)return;
  editing=true;
  try {
    const result=await api('/api/site',body);
    applyLayout(result);
    if(state.selected&&body.action!=='wall')await choose(...state.selected);
    log(state.layoutOnly?'已暂存据点改动。此方案可导出地图设计。':'已暂存据点或城市对改动。');
  } catch(error){log(error.message,true);}
  finally{editing=false;}
}
$('siteChoice').onchange=showSiteLinks;
$('siteReplacement').onchange=updateDeleteRecipientHint;
$('siteFilter').oninput=refreshSiteBatch;
$('batchSiteChoice').onchange=()=>{
  for(const option of $('batchSiteChoice').options) {
    if(option.selected)chosenSiteIds.add(+option.value);
    else chosenSiteIds.delete(+option.value);
  }
  refreshDeleteRecipients();
};
$('selectCircle').onclick=()=>{
  const site=currentSite();
  if(!site)return;
  chosenSiteIds=new Set(data.regions.filter(row=>row.city===site.city && (row.kind===15||row.kind===16)).map(row=>row.id));
  $('siteFilter').value='';
  refreshSiteBatch();
  refreshDeleteRecipients();
};
$('clearSites').onclick=()=>{chosenSiteIds.clear();refreshSiteBatch();refreshDeleteRecipients();};
$('siteKind').onchange=()=>{const kind=$('siteKind').value;$('siteCity').disabled=kind==='16';$('initialSite').hidden=kind==='15';void loadInitialOwners();};
$('locateSite').onclick=()=>{const site=currentSite();if(site)jump(...site.center);};
$('moveSite').onclick=()=>{
  const site=currentSite();
  if(!site||!state.selected)return log('请选择据点和目标格',true);
  return editSite({action:'move',id:site.id,point:state.selected});
};
$('addSite').onclick=()=>{
  if(!state.selected)return log('请选择新增据点的目标格',true);
  return editSite({action:'add',kind:+$('siteKind').value,name:$('siteName').value,
    city:+$('siteCity').value,point:state.selected,initial:initialSiteOptions()});
};
function askMapDecision(title,message,confirmLabel,notice=false,choices=null) {
  const dialog=$('mapDecision');
  $('decisionTitle').textContent=title;
  $('decisionContent').textContent=message;
  $('decisionApply').textContent=confirmLabel;
  const list=$('decisionChoices');
  list.hidden=!choices?.length;
  list.replaceChildren();
  for(const choice of choices??[]) {
    const label=document.createElement('label'), input=document.createElement('input');
    label.className='check';
    input.type='checkbox';
    input.value=typeof choice==='string'?choice:choice.value;
    label.append(input,document.createTextNode(typeof choice==='string'?choice:choice.label));
    list.append(label);
  }
  dialog.querySelector('[value="cancel"]').hidden=notice;
  dialog.returnValue='cancel';
  return new Promise(resolve=>{
    dialog.addEventListener('close',()=>resolve(dialog.returnValue==='apply'),{once:true});
    dialog.showModal();
  });
}
async function previewSiteChange(body,picker) {
  try {
    return {body,preview:await api('/api/layout',body)};
  } catch(error) {
    if(!picker||error.code!=='region-link-limit')throw error;
    if(!body.split){
      const retry=await askMapDecision('接收府域的陆路邻接超限',
        `${error.message}\n\n可以按可通行边界分给多个相邻府，再重新检查。`,'分摊后重新预览');
      if(!retry)return null;
      $('splitDeletedArea').checked=true;
      return previewSiteChange({...body,split:true},picker);
    }
    const alternatives=[...picker.options].map(option=>Number(option.value))
      .filter(id=>id && id!==body.replacement).slice(0,8);
    if(!alternatives.length)throw error;
    const search=await askMapDecision('分摊后仍有陆路邻接超限',
      `${error.message}\n\n可以试算附近其他接收府域，找到可行方案后再确认。`,'查找其他接收府域');
    if(!search)return null;
    log('正在检查附近的其他接收府域…');
    for(const replacement of alternatives){
      const candidate={...body,replacement};
      try {
        const preview=await api('/api/layout',candidate);
        return {body:candidate,preview};
      } catch(alternativeError) {
        if(alternativeError.code!=='region-link-limit')throw alternativeError;
      }
    }
    throw Error(`${error.message}\n附近 ${alternatives.length} 个备选接收府域也未通过校验。请手动更换接收府，或分批调整边界。`);
  }
}
async function applySiteBatch(body,replacementPicker=null) {
  if(editing)return;
  editing=true;
  const deleting=body.action==='delete';
  const triggers=deleting?[$('deleteSite'),$('batchDeleteSites')]:[];
  for(const button of triggers)button.disabled=true;
  try {
    if(deleting)log('正在预览删除和府域分配…');
    const proposed=await previewSiteChange(body,replacementPicker);
    if(!proposed)return;
    body=proposed.body;
    const preview=proposed.preview;
    previewSiteCells=new Set(preview.changed.map(point=>point.join(',')));
    rebuildRules();
    draw();
    const sections=[`格子变动 ${preview.modifiedTiles} 格`];
    if(deleting){
      const recipient=regionById.get(body.replacement);
      sections.push(`接收府域 ${recipient.name}（${cityNameById.get(recipient.city)}都市圈）`);
    }
    if(preview.removed.length)sections.push(`删除 ${preview.removed.length} 个据点\n${preview.removed.join('、')}`);
    if(preview.added.length)sections.push(`新增 ${preview.added.length} 个据点\n${preview.added.join('、')}`);
    if(preview.reassigned.length)sections.push(`改挂都市圈 ${preview.reassigned.length} 处\n${preview.reassigned.join('、')}`);
    if(preview.incomes.length)sections.push(`基础值调整（金钱 / 粮食 / 募兵）\n${preview.incomes.map(item=>
      `${item.name}  ${item.before.join(' / ')} → ${item.after.join(' / ')}`).join('\n')}`);
    if(preview.newLinks.length)sections.push(`新增府相邻对\n${preview.newLinks.map(pair=>pair.join('—')).join('、')}`);
    if(preview.removedLinks.length)sections.push(`移除府相邻对\n${preview.removedLinks.map(pair=>pair.join('—')).join('、')}`);
    if(preview.removedCityLinks.length)sections.push(`移除都市连接\n${preview.removedCityLinks.map(pair=>pair.map(id=>cityNameById.get(id)??`设施 ${id}`).join('—')).join('、')}`);
    if(!await previewWorkbench('预览据点改动',sections.join('\n\n')))return;
    applyLayout(await api('/api/layout',{...body,revision:preview.revision}));
    if(state.selected)await choose(...state.selected);
    log('已应用本次批量改动，可用 Ctrl+Z 整体撤回。');
  } catch(error){
    log(error.message,true);
    if(deleting)await askMapDecision('无法预览删除',
      error.code==='region-link-limit'
        ?`${error.message}\n\n请换一个接收府域，或分批删减并先调整相邻的府域边界。`:error.message,
      '返回修改',true);
  } finally{
    for(const button of triggers)button.disabled=false;
    previewSiteCells=null;rebuildRules();draw();editing=false;
  }
}
$('deleteSite').onclick=()=>{
  const site=currentSite();
  if(site)return applySiteBatch({action:'delete',ids:[site.id],replacement:+$('siteReplacement').value,
    includePrefectures:site.kind===16 && $('deletePrefectures').checked,
    split:$('splitDeletedArea').checked},$('siteReplacement'));
};
$('batchDeleteSites').onclick=()=>applySiteBatch({action:'delete',ids:[...chosenSiteIds],
  replacement:+$('batchReplacement').value,
  includePrefectures:$('deletePrefectures').checked && [...chosenSiteIds].some(id=>regionById.get(id)?.kind===16),
  split:$('splitDeletedArea').checked},$('batchReplacement'));
$('batchReassignSites').onclick=()=>applySiteBatch({action:'reassign',ids:[...chosenSiteIds].filter(id=>regionById.get(id)?.kind===15),
  city:+$('deleteCity').value});
$('batchPartition').onclick=()=>applySiteBatch({action:'partition',ids:[...chosenSiteIds]});
$('fillPrefectures').onclick=()=>{
  const site=currentSite();
  if(site?.kind===16)return applySiteBatch({action:'fill-prefectures',ids:[site.id],count:+$('targetPrefectures').value});
};
function changeIncome(ids) {
  const income=['regionGold','regionFood','regionTroops'].map(id=>$(id).value===''?null:+$(id).value);
  return applySiteBatch({action:'income',ids,income});
}
$('applySiteIncome').onclick=()=>{const site=currentSite();if(site)return changeIncome([site.id]);};
$('applyBatchIncome').onclick=()=>changeIncome([...chosenSiteIds].filter(id=>[15,16].includes(regionById.get(id)?.kind)));
for(const [id,enabled] of [['linkSite',true],['unlinkSite',false]]) {
  $(id).onclick=()=>{const site=currentSite();if(site)return editSite({action:'link',city:site.city,other:+$('sitePair').value,enabled});};
}
$('undoSite').onclick=()=>editSite({action:'undo'});
$('redoSite').onclick=()=>editSite({action:'redo'});
$('resetMap').onclick=async()=>{
  if(!mesh || editing || !await askMapDecision('恢复原始地图','清除当前编辑与自动恢复点，并恢复原始地图到画布。','恢复原始地图'))return;
  editing=true;
  try {
    clearTimeout(autosaveTimer);
    await api('/api/draft',{action:'discard'});
    const result=await api('/api/reset',{});
    if(result.reload){clearTimeout(autosaveTimer);location.reload();return;}
    state.heightStrokes=[];
    selectedCells.clear();
    [state.shiftX,state.shiftY]=data.alignment;
    $('shiftX').value=state.shiftX;
    $('shiftY').value=state.shiftY;
    applyLayout(result,true,false);
    activeDraft=null;
    updateDirty(false);
    clearTimeout(autosaveTimer);
    updateBatch();
    if(state.selected)await choose(...state.selected);
    log('已恢复打开时的地图、地形、高度、贴图和据点。');
  } catch(error){log(error.message,true);}
  finally { editing=false; }
};
function beginHostSave() {
  const host=window.chrome?.webview;
  if(!host)return Promise.resolve();
  return new Promise((resolve,reject)=>{
    const onMessage=message=>{
      if(message.data!=='MAP_SAVE_READY')return;
      clearTimeout(timer);
      host.removeEventListener('message',onMessage);
      resolve();
    };
    const timer=setTimeout(()=>{
      host.removeEventListener('message',onMessage);
      reject(Error('主窗口未响应，请重新打开编辑器后保存。'));
    },5000);
    host.addEventListener('message',onMessage);
    host.postMessage('MAP_SAVE_BEGIN');
  });
}
async function saveGame(recovery=null){
  if(!mesh||editing||(!recovery&&state.layoutOnly))return;
  const settings=exportSettings();
  editing=true;
  const button=$(recovery?'resumeGameSave':'saveGame');
  const buttonLabel=button.textContent;
  button.disabled=true;
  let progressTimer, saving=false, stage='';
  try {
    const source=recovery?`\n续写目录\n${recovery}\n使用目录内生成的地图及剧本。写入后会重新读取地图。`
      :`\n目标剧本：${settings.scenarios.join('、')||'未选'}。`;
    const message=`游戏目录\n${data.game}\n\n将直接覆盖地图文件。本次覆盖不会另建备份。\n共享地图改动可能影响这个目录中的其他剧本。${source}\n请先退出游戏。`;
    if(!await askMapDecision('确认覆盖游戏目录',message,'确认覆盖'))return;
    await beginHostSave();
    saving=true;
    const started=Date.now();
    button.textContent='正在准备保存…';
    const poll=async()=>{
      try {
        const response=await fetch('/api/save-progress',{signal:AbortSignal.timeout(2500)});
        const status=await response.json();
        if(!saving)return;
        if(status.stage&&status.stage!==stage){
          stage=status.stage;
          log(stage);
          window.chrome?.webview?.postMessage(stage+'…');
        }
        button.textContent=`正在保存… ${Math.floor((Date.now()-started)/1000)} 秒`;
      } catch {
        if(saving)button.textContent='等待保存进程响应…';
      } finally {
        if(saving)progressTimer=setTimeout(poll,800);
      }
    };
    progressTimer=setTimeout(poll,300);
    const result=await api('/api/save-game',{confirm:true,game:data.game,recovery,...settings});
    saving=false;
    clearTimeout(progressTimer);
    button.textContent='已写入，正在重读…';
    log(result.files.length?`已覆盖 ${result.files.length} 个文件。`:'游戏目录已是当前版本。');
    try {
      await api('/api/open',{game:data.game});
      window.chrome?.webview?.postMessage('MAP_SAVE_END');
      location.reload();
    } catch(error) {
      log(`文件已保存，重新读取失败：${error.message}`,true);
    }
  } catch(error){
    if(error.code==='missing-baseline' && await offerBaselineMigration(error))return;
    const message=error.recovery?`${error.message}\n生成结果已保留，可恢复：${error.recovery}`
      :`保存中断：${error.message}`;
    log(message,true);
    window.chrome?.webview?.postMessage(message);
  }
  finally{
    saving=false;
    clearTimeout(progressTimer);
    window.chrome?.webview?.postMessage('MAP_SAVE_END');
    editing=false;button.disabled=!recovery&&state.layoutOnly;button.textContent=buttonLabel;
  }
}
$('saveGame').onclick=()=>saveGame();
$('resumeGameSave').onclick=()=>{
  const folder=$('recoveryFolder').value.trim().replace(/^"|"$/g,'');
  if(folder)return saveGame(folder);
  log('请填写包含修改记录.json 的目录。',true);
};
for(const [id,kind] of [['exportDesign','design'],['exportOriginal','original']]){
  $(id).onclick=async()=>{
    $(id).disabled=true;
    try{
      const result=await api('/api/export',{[kind]:true,name:$('exportName').value,shiftX:state.shiftX,shiftY:state.shiftY});
      log(`已保存到 ${result.output}`);
    }catch(error){log(error.message,true);}
    finally{$(id).disabled=false;}
  };
}
$('gridVisible').onchange=()=>draw();
$('waterMismatch').onchange=()=>draw();
$('territoryFill').onchange=()=>draw();
$('territoryMode').onchange=()=>{
  if(state.selected)void choose(...state.selected);
  else draw();
};
async function setRegionCity(restore) {
  if(!state.selected)return;
  const region=regionById.get(areaAt(...state.selected));
  if(!region)return;
  try {
    const r=await api('/api/region-city',{region:region.id,
      city:restore?region.originalCity:Number($('regionCity').value)});
    region.city=r.city;
    region.originalCity=r.originalCity;
    const updated=await api('/api/state');
    state.siteChanges=updated.siteChanges;
    applyLayout(updated);
    $('area').querySelector(`option[value="${region.id}"]`).textContent=
      `${region.id} · ${region.name}（${cityNameById.get(r.city)??r.city}）`;
    rebuildRules();
    await choose(...state.selected);
    log(`${region.name} → ${cityNameById.get(r.city)??r.city}`);
  } catch(error) {log(error.message,true);}
}
$('applyRegionCity').onclick=()=>setRegionCity(false);
$('restoreRegionCity').onclick=()=>setRegionCity(true);
$('waterVisible').onchange=()=>draw();
$('waterLevel').oninput=()=>{draw();queueChecks();};
$('jumpBtn').onclick=()=>jump(+$('jumpX').value,+$('jumpY').value);
for(const id of ['shiftX','shiftY']) $(id).addEventListener('change',()=>{
  state.shiftX=+$('shiftX').value;
  state.shiftY=+$('shiftY').value;
  refreshPreview();
  noteWorkbenchEdit();
});
$('grassDetail').onchange=()=>draw();
for (const id of ['facilityVisible','plantVisible','propVisible','decalVisible','clearPlants','clearRocks']) $(id).onchange=()=>draw();
$('clearDecals').onchange=()=>{filterDecalPreview();draw();};

function updateNativePaint() {
  nativeGround?.updatePaint(state.edits.values(),hexPoints);
}

async function loadNativeGround() {
  const view = new NativeGroundView(gl);
  try {
    nativeGround = await view.load(api);
    const options=view.materialLabels.map((name,id)=>new Option(`${id} · ${name}`,id));
    $('nativeMaterial').replaceChildren(...options);
    document.body.dataset.nativeGround='true';
    refreshPreview();
    return true;
  } catch (error) {
    nativeGround = null;
    view.dispose();
    console.error(error);
    return false;
  }
}

async function loadFieldScene() {
  try {
    const view = new FieldSceneView(gl,link(fieldModelVertex,fieldModelFragment),()=>draw());
    const {water,decals}=await view.init(api,data,center);
    fieldScene = view;
    fieldScene.updateFacilities(data,state.edits);
    draw();
    const nativeWater=new NativeWaterView(gl,link(nativeWaterVertex,nativeWaterFragment));
    if (await nativeWater.load(water)) {
      nativeWater.updateTerrain(vertices,N);
      waterView=nativeWater;
      draw();
    }
    fieldDecals=await new FieldDecalView(gl).load(decals);
    filterDecalPreview();
    draw();
    return waterView!==null;
  } catch (error) {
    console.error(error);
    return false;
  }
}

async function loadOriginalResources() {
  const [ground,scene]=await Promise.all([loadNativeGround(),loadFieldScene()]);
  if(ground && scene) {
    const message='原版地表、道路、水波和场景模型已载入。';
    log(message);
    window.chrome?.webview?.postMessage(message);
  } else {
    const missing=[!ground?'地表材质':'',!scene?'场景或水面材质':''].filter(Boolean).join('、');
    log(`未能载入${missing}，可检查游戏目录和显卡支持。`,true);
  }
}
$('exposure').oninput=()=>{$('exposureValue').textContent=(+$('exposure').value).toFixed(1);draw()};
for(const id of ['tileRadius','heightRadius'])$(id).oninput=()=>{$(id+'Value').textContent=`${$(id).value} ${id==='tileRadius'?'格':'采样'}`};
$('applyBtn').onclick=async()=>{if(!state.selected)return log('请先选择格子',true);const[x,y]=state.selected,body={x,y,terrain:+$('terrain').value,area:+$('area').value,heightDelta:+$('delta').value};try{const r=await api('/api/edit',body);applyLayout(r);log(`已暂存 (${x}, ${y}) → ${terrainNames[body.terrain]} / 地区 ${body.area}`)}catch(e){log(e.message,true)}};
$('undoBtn').onclick=async()=>{if(!state.selected)return;const[x,y]=state.selected;try{applyLayout(await api('/api/undo',{x,y}));log(`已撤销 (${x}, ${y})`)}catch(e){log(e.message,true)}};
$('undoStrokeBtn').onclick=async()=>{await travelHistory('undo');};
$('exportBtn').onclick=async()=>{const btn=$('exportBtn');btn.disabled=true;btn.textContent='正在重建资源…';log('正在同步地图规则、剧本校验、G1T/KHM 高度及 BC3 地表…');try{const r=await api('/api/export',{name:$('exportName').value,...exportSettings()});log(`导出完成：${r.output}（${r.tiles} 格、${r.regions} 个府域改挂）`)}catch(e){log(`导出失败：${e.message}`,true)}finally{btn.disabled=state.layoutOnly;btn.textContent='导出独立测试包'}};
$('openBtn').onclick=async()=>{
  if(editing)return;
  editing=true;
  const btn=$('openBtn');
  try{
    if(unsavedProject) {
      if(!await askMapDecision('切换游戏目录','当前工程有未保存改动。切换前将生成自动恢复点。','切换目录'))return;
      clearTimeout(autosaveTimer);
      await api('/api/draft',{action:'autosave',name:activeDraft||undefined,...projectSettings()});
    }
    btn.disabled=true;btn.textContent='读取中…';
    await api('/api/open',{game:$('gamePath').value});
    location.reload();
  }catch(error){log(`读取失败：${error.message}`,true);}
  finally{editing=false;btn.disabled=false;btn.textContent='读取此目录';}
};
async function start(){if(!gl){const message='当前视图无法使用 WebGL 2。';log(message,true);window.chrome?.webview?.postMessage(message);return}try{data=await api('/api/state');citySites=data.regions.filter(r=>r.kind===16);for(const r of citySites){cityNameById.set(r.city,r.name);$('regionCity').append(new Option(r.name,r.city));}for(const r of data.regions)regionById.set(r.id,r);[state.shiftX,state.shiftY]=data.alignment;$('shiftX').value=state.shiftX;$('shiftY').value=state.shiftY;$('gameName').textContent=data.game;$('gamePath').value=data.game; $('area').append(new Option('0 · 无地区', '0'));for(const region of data.regions){const option=document.createElement('option');option.value=region.id;option.textContent=`${region.id} · ${region.name}（${cityNameById.get(region.city)??region.city}）`;$('area').append(option)}for(const e of data.edits)state.edits.set(`${e.x},${e.y}`,e);state.heightStrokes=data.heightStrokes||[];applyLayout(data,false);const loadImage=url=>new Promise((resolve,reject)=>{const im=new Image();im.onload=()=>resolve(im);im.onerror=reject;im.src=url});const [raw,img,norm,grass]=await Promise.all([fetch('/api/height.bin').then(r=>r.arrayBuffer()),loadImage('/api/texture.png'),loadImage('/api/normal.png'),loadImage('/api/grass.png')]);height=new Float32Array(raw);if(height.length!==H*H||img.width!==4096||norm.width!==4096||grass.width!==1024)throw Error('高度或纹理尺寸异常');sourceImage=img;normalImage=norm;grassImage=grass;texCanvas=document.createElement('canvas');texCanvas.width=4096;texCanvas.height=4096;texContext=texCanvas.getContext('2d');texContext.drawImage(img,0,0,4096,4096);init();refreshPreview();queueChecks(0);await loadScenarioList();void refreshProjectLists(true);void loadOriginalResources();window.chrome?.webview?.postMessage('MAP_WORKBENCH_READY')}catch(e){log(`载入失败：${e.message}`,true);window.chrome?.webview?.postMessage(`三维地表载入失败：${e.message}`);console.error(e)}}setupWorkbench();start();
