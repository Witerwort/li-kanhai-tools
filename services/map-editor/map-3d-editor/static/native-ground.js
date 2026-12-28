const nativeGroundShader = `
uniform bool uNativeGround, uHasGroundPaint;
uniform highp usampler2D uGroundControl,uGroundPaint;
uniform highp sampler2DArray uGroundAlbedo, uGroundNormal, uGroundReflectance;
uniform sampler2D uGroundExtra;
uniform highp sampler2D uGroundAuxiliary; // Elevation in native mode, grass in the overview fallback.
uniform vec2 uGroundBlend;
uniform vec3 uGroundPalette[18];

struct GroundSample {
  vec4 albedo;
  vec3 normal;
  vec4 reflectance;
  float relief;
};

uvec3 groundControl(ivec2 at) {
  ivec2 point=clamp(at,ivec2(0),ivec2(2048));
  uint edited=uHasGroundPaint?texelFetch(uGroundPaint,point,0).r:0u;
  return edited>0u?uvec3(edited-1u,255u,0u):texelFetch(uGroundControl,point,0).rgb;
}

float detailHash(vec2 point) {
  vec3 p=fract(vec3(point.xyx)*vec3(0.1031,0.1030,0.0973));
  p+=dot(p,p.yzx+33.33);
  return fract((p.x+p.y)*p.z);
}

float detailNoise(vec2 point) {
  vec2 cell=floor(point),t=fract(point);
  t=t*t*(3.0-2.0*t);
  return mix(mix(detailHash(cell),detailHash(cell+vec2(1,0)),t.x),
    mix(detailHash(cell+vec2(0,1)),detailHash(cell+vec2(1,1)),t.x),t.y);
}

vec2 detailOffset(float index) {
  return vec2(detailHash(vec2(index,17.0)),detailHash(vec2(index,53.0)));
}

GroundSample groundSample(uint index, vec2 world, vec2 dx, vec2 dy) {
  vec3 material = uGroundPalette[int(index)];
  // The editor shows details at a larger scale so the original rock and
  // soil features remain visible at the distance used for hex editing.
  vec2 scale=material.yz*8.0;
  vec2 uv=world/scale;
  // Blend two phases of the same original texture. The phase is chosen
  // in world space and has no relation to any logical hex or district.
  float phase=detailNoise(uv*0.83)*10.0;
  float phaseIndex=floor(phase);
  vec3 a=vec3(uv+detailOffset(phaseIndex),material.x);
  vec3 b=vec3(uv+detailOffset(phaseIndex+1.0),material.x);
  dx/=scale;
  dy/=scale;
  float blend=smoothstep(0.22,0.78,fract(phase));
  vec4 albedo=mix(textureGrad(uGroundAlbedo,a,dx,dy),textureGrad(uGroundAlbedo,b,dx,dy),blend);
  vec4 normalHeight=mix(textureGrad(uGroundNormal,a,dx,dy),textureGrad(uGroundNormal,b,dx,dy),blend);
  vec4 reflectance=mix(textureGrad(uGroundReflectance,a,dx,dy),
    textureGrad(uGroundReflectance,b,dx,dy),blend);
  return GroundSample(albedo,
                      normalHeight.xyz,
                      reflectance,normalHeight.a);
}

GroundSample blendGround(GroundSample a, GroundSample b, float t) {
  return GroundSample(mix(a.albedo, b.albedo, t),
                      mix(a.normal, b.normal, t),
                      mix(a.reflectance, b.reflectance, t),
                      mix(a.relief,b.relief,t));
}

GroundSample groundSampleAt(uvec3 control,vec2 world,vec2 dx,vec2 dy) {
  GroundSample primary=groundSample(control.r,world,dx,dy);
  if(control.g==255u || control.g==control.r || control.b==0u) return primary;
  return blendGround(primary,groundSample(control.g,world,dx,dy),float(control.b)/255.0);
}

GroundSample groundAt(vec2 coord, vec2 world, vec2 dx, vec2 dy) {
  ivec2 lower = ivec2(floor(coord));
  vec2 fraction = fract(coord);
  uvec3 i=groundControl(lower),j=groundControl(lower+ivec2(1,0));
  uvec3 k=groundControl(lower+ivec2(0,1)),l=groundControl(lower+ivec2(1,1));
  GroundSample a=groundSampleAt(i,world,dx,dy);
  if (i==j && j==k && k==l) return a;
  GroundSample b=a,c=a,d=a;
  if(i!=j) b=groundSampleAt(j,world,dx,dy);
  if(j==k) c=b;
  else if(i!=k) c=groundSampleAt(k,world,dx,dy);
  if(j==l) d=b;
  else if(k==l) d=c;
  else if(i!=l) d=groundSampleAt(l,world,dx,dy);
  return blendGround(blendGround(a, b, fraction.x), blendGround(c, d, fraction.x), fraction.y);
}

vec3 groundNormal(GroundSample ground,vec3 normal,vec3 direction,vec3 across) {
  vec3 tangent=normalize(direction-normal*dot(direction,normal));
  vec3 bitangent=cross(tangent,normal);
  bitangent*=dot(bitangent,across)<0.0?-1.0:1.0;
  return normalize(mat3(tangent,bitangent,normal)*(ground.normal*2.0-1.0));
}

GroundSample sampleGroundSurface(vec2 coord, vec3 world, vec3 normal,vec3 dx,vec3 dy) {
  // The game projects along the dominant surface axes on cliffs.
  vec3 weights=max(abs(normal)-0.45,0.0);
  weights/=weights.x+weights.y+weights.z;
  GroundSample ground=GroundSample(vec4(0.0),vec3(0.0),vec4(0.0),0.0);
  if (weights.y>0.0) {
    ground=groundAt(coord,world.xz,dx.xz,dy.xz);
    ground.normal=groundNormal(ground,normal,vec3(1,0,0),vec3(0,0,1));
  }
  float used=weights.y;
  if (weights.x>0.0) {
    GroundSample side=groundAt(coord,world.yz,dx.yz,dy.yz);
    side.normal=groundNormal(side,normal,vec3(0,1,0),vec3(0,0,1));
    used+=weights.x;
    ground=blendGround(ground,side,weights.x/used);
  }
  if (weights.z>0.0) {
    GroundSample side=groundAt(coord,world.xy,dx.xy,dy.xy);
    side.normal=groundNormal(side,normal,vec3(1,0,0),vec3(0,1,0));
    ground=blendGround(ground,side,weights.z);
  }
  ground.normal=normalize(ground.normal);
  return ground;
}

float terrainElevation(vec2 world) {
  return textureLod(uGroundAuxiliary,(world+0.5)/2049.0,0.0).r*0.01;
}

vec3 terrainNormal(vec2 world) {
  float dx=terrainElevation(world+vec2(1,0))-terrainElevation(world-vec2(1,0));
  float dz=terrainElevation(world+vec2(0,1))-terrainElevation(world-vec2(0,1));
  return normalize(vec3(-dx,2.0,-dz));
}

float terrainSunVisibility(vec2 point,vec3 sunDir) {
  vec2 direction=normalize(sunDir.xz);
  float slope=sunDir.y/length(sunDir.xz);
  float start=terrainElevation(point)+0.35;
  float blocked=0.0;
  float reach=3.0;
  for (int step=0;step<8;step++) {
    float beyond=terrainElevation(point+direction*reach)-start-reach*slope;
    blocked=max(blocked,smoothstep(0.0,0.3+reach*0.04,beyond));
    reach*=1.72;
  }
  return 1.0-blocked;
}
`;

class NativeGroundView {
  constructor(gl) {
    this.gl = gl;
    this.objects = [];
  }

  async load(getInfo) {
    const gl = this.gl;
    const dxt = gl.getExtension('WEBGL_compressed_texture_s3tc');
    if (!dxt) throw Error('当前显卡环境无法载入原版 BC3 材质数组');
    const {palette,size,layers,levels,extraSize,extraLevels,blendOffset,blendRange,
           materialLabels,materialColors,terrainPalette}
      = await getInfo('/api/ground-materials');
    if (palette.length !== 18 || layers > gl.getParameter(gl.MAX_ARRAY_TEXTURE_LAYERS)) {
      throw Error('地表调色表或材质层数超出支持范围');
    }
    this.palette = new Float32Array(palette.flat());
    this.blend = [blendOffset,blendRange];
    this.materialLabels=materialLabels;
    this.materialColors=materialColors;
    this.terrainPalette=terrainPalette;
    const control = await this.bytes('/api/ground-materials/control', 2049 * 2049 * 3);
    this.originalControl=control;
    this.control = this.makeTexture(gl.TEXTURE_2D);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGB8UI, 2049, 2049, 0,
                  gl.RGB_INTEGER, gl.UNSIGNED_BYTE, control);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    this.paint = this.makeTexture(gl.TEXTURE_2D);
    gl.texStorage2D(gl.TEXTURE_2D,1,gl.R8UI,2049,2049);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);

    this.arrays = [];
    const target = gl.TEXTURE_2D_ARRAY;
    for (let channel = 0; channel < 3; channel++) {
      const texture = this.makeTexture(target);
      this.arrays.push(texture);
      gl.texParameteri(target, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      gl.texParameteri(target, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(target, gl.TEXTURE_MAX_LEVEL, levels - 1);
      const aniso=gl.getExtension('EXT_texture_filter_anisotropic');
      if (aniso) gl.texParameterf(target,aniso.TEXTURE_MAX_ANISOTROPY_EXT,
        Math.min(8,gl.getParameter(aniso.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
      for (let level = 0; level < levels; level++) {
        const width = size >> level;
        const length = Math.max(1, width / 4) ** 2 * 16 * layers;
        const pixels = await this.bytes(`/api/ground-materials/${channel}/${level}`, length);
        gl.bindTexture(target, texture);
        gl.compressedTexImage3D(target, level, dxt.COMPRESSED_RGBA_S3TC_DXT5_EXT,
                                width, width, layers, 0, pixels);
        const error = gl.getError();
        if (error !== gl.NO_ERROR) throw Error(`无法载入原版近景纹理（WebGL ${error}）`);
      }
    }
    const extraLengths=Array.from({length:extraLevels},(_,level)=>
      Math.max(1,(extraSize>>level)/4)**2*8);
    const color=await this.bytes('/api/ground-materials/extra',extraLengths.reduce((a,b)=>a+b,0));
    const map=gl.TEXTURE_2D;
    this.extra=this.makeTexture(map);
    gl.texParameteri(map,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(map,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.texParameteri(map,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
    gl.texParameteri(map,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
    gl.texParameteri(map,gl.TEXTURE_MAX_LEVEL,extraLevels-1);
    let position=0;
    for (const [level,length] of extraLengths.entries()) {
      const side=extraSize>>level;
      gl.compressedTexImage2D(map,level,dxt.COMPRESSED_RGB_S3TC_DXT1_EXT,side,side,0,
                              color.subarray(position,position+length));
      position+=length;
    }
    if(gl.getError()!==gl.NO_ERROR) throw Error('无法载入原版地表额外颜色图');
    return this;
  }

  async bytes(url, length) {
    const response = await fetch(url);
    if (!response.ok) throw Error('无法读取原版近景纹理');
    const bytes = new Uint8Array(await response.arrayBuffer());
    if (bytes.length !== length) throw Error('原版纹理长度不符');
    return bytes;
  }

  makeTexture(target) {
    const texture = this.gl.createTexture();
    this.objects.push(texture);
    this.gl.bindTexture(target, texture);
    return texture;
  }

  bind(program) {
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE3);
    gl.bindTexture(gl.TEXTURE_2D, this.control);
    gl.uniform3fv(gl.getUniformLocation(program, 'uGroundPalette[0]'), this.palette);
    gl.uniform2fv(gl.getUniformLocation(program, 'uGroundBlend'), this.blend);
    this.arrays.forEach((texture, index) => {
      gl.activeTexture(gl.TEXTURE4 + index);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY, texture);
    });
    gl.uniform1i(gl.getUniformLocation(program, 'uHasGroundPaint'), this.hasPaint ? 1 : 0);
    gl.activeTexture(gl.TEXTURE7);
    gl.bindTexture(gl.TEXTURE_2D, this.paint);
    gl.activeTexture(gl.TEXTURE8);
    gl.bindTexture(gl.TEXTURE_2D, this.extra);
  }

  paletteIndex(edit) {
    return edit.palette ?? this.terrainPalette[edit.material ?? edit.terrain];
  }

  updatePaint(edits, boundaries) {
    const mask = [...edits].filter(edit=>this.paletteIndex(edit)!==undefined);
    this.hasPaint = mask.length > 0;
    const size=2049;
    if(!this.hasPaint&&!this.mask)return;
    const coverage=new Uint8Array(size*size);
    let x0=size,y0=size,x1=-1,y1=-1;
    for (const edit of mask) {
      const corners=boundaries(edit.x,edit.y);
      const value=this.paletteIndex(edit)+1;
      const xMin=Math.max(0,Math.ceil(corners[3][0]));
      const xMax=Math.min(size-1,Math.floor(corners[0][0]));
      const yMin=Math.max(0,Math.ceil(corners[4][1]));
      const yMax=Math.min(size-1,Math.floor(corners[1][1]));
      const verticalSpan=corners[1][1]-corners[0][1];
      const cornerWidth=corners[0][0]-corners[1][0];
      for(let y=yMin;y<=yMax;y++){
        const inset=Math.abs(y-corners[0][1])*cornerWidth/verticalSpan;
        const left=Math.max(xMin,Math.ceil(corners[3][0]+inset));
        const right=Math.min(xMax,Math.floor(corners[0][0]-inset));
        if(left<=right) coverage.fill(value,y*size+left,y*size+right+1);
      }
    }
    const previous=this.mask;
    if(previous) {
      for(let index=0;index<coverage.length;index++) {
        if(previous[index]===coverage[index])continue;
        const x=index%size,y=Math.floor(index/size);
        x0=Math.min(x0,x);x1=Math.max(x1,x);y0=Math.min(y0,y);y1=Math.max(y1,y);
      }
    } else { x0=y0=0;x1=y1=size-1; }
    this.mask=coverage;
    if(x1<0)return;
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE7);
    gl.bindTexture(gl.TEXTURE_2D, this.paint);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT,1);
    gl.pixelStorei(gl.UNPACK_ROW_LENGTH,size);
    gl.pixelStorei(gl.UNPACK_SKIP_ROWS,y0);
    gl.pixelStorei(gl.UNPACK_SKIP_PIXELS,x0);
    gl.texSubImage2D(gl.TEXTURE_2D,0,x0,y0,x1-x0+1,y1-y0+1,gl.RED_INTEGER,gl.UNSIGNED_BYTE,coverage);
    gl.pixelStorei(gl.UNPACK_ROW_LENGTH,0);
    gl.pixelStorei(gl.UNPACK_SKIP_ROWS,0);
    gl.pixelStorei(gl.UNPACK_SKIP_PIXELS,0);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT,4);
  }

  dispose() {
    this.objects.forEach(texture => this.gl.deleteTexture(texture));
  }
}

function createGroundFallback(gl) {
  const control=gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D,control);
  gl.texStorage2D(gl.TEXTURE_2D,1,gl.R8UI,1,1);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
  const array=gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D_ARRAY,array);
  gl.texStorage3D(gl.TEXTURE_2D_ARRAY,1,gl.RGBA8,1,1,1);
  const paint=gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D,paint);
  gl.texStorage2D(gl.TEXTURE_2D,1,gl.RGBA8,1,1);
  return {bind() {
    gl.activeTexture(gl.TEXTURE3);
    gl.bindTexture(gl.TEXTURE_2D,control);
    for (let unit=4;unit<=6;unit++) {
      gl.activeTexture(gl.TEXTURE0+unit);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY,array);
    }
    gl.activeTexture(gl.TEXTURE7);
    gl.bindTexture(gl.TEXTURE_2D,control);
    gl.activeTexture(gl.TEXTURE8);
    gl.bindTexture(gl.TEXTURE_2D,paint);
  },bindDecals() {
    gl.activeTexture(gl.TEXTURE9);
    gl.bindTexture(gl.TEXTURE_2D,control);
    gl.activeTexture(gl.TEXTURE10);
    gl.bindTexture(gl.TEXTURE_2D,paint);
    for(let unit=11;unit<=14;unit++){
      gl.activeTexture(gl.TEXTURE0+unit);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY,array);
    }
  }};
}
