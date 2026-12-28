const fieldDecalShader = `
uniform bool uFieldDecals;
uniform highp usampler2D uDecalLookup;
uniform highp sampler2D uDecalInfo;
uniform highp sampler2DArray uDecalAlbedo,uDecalNormal,uDecalReflectance,uDecalGloss;

vec3 rotateDecal(vec4 rotation,vec3 position) {
  return position+2.0*cross(rotation.xyz,cross(rotation.xyz,position)+rotation.w*position);
}

void applyFieldDecals(vec3 world,inout vec3 color,inout vec3 normal,inout vec4 reflectance) {
  if(!uFieldDecals)return;
  vec3 worldDx=dFdx(world),worldDy=dFdy(world);
  ivec2 tile=clamp(ivec2(world.xz/32.0),ivec2(0),ivec2(63));
  for(int bank=0;bank<2;bank++) {
    uvec4 ids=texelFetch(uDecalLookup,ivec2(tile.x*2+bank,tile.y),0);
    for(int slot=0;slot<4;slot++) {
      if(ids[slot]==0u)break;
      int item=int(ids[slot])-1;
      vec4 center=texelFetch(uDecalInfo,ivec2(0,item),0);
      vec4 rotation=texelFetch(uDecalInfo,ivec2(1,item),0);
      vec3 scale=texelFetch(uDecalInfo,ivec2(2,item),0).xyz;
      vec3 local=rotateDecal(rotation,world-center.xyz)/scale;
      if(any(greaterThan(abs(local),vec3(0.5))))continue;
      vec3 uv=vec3(local.x+0.5,0.5-local.z,center.w);
      vec2 dx=(rotateDecal(rotation,worldDx)/scale).xz*vec2(1.0,-1.0);
      vec2 dy=(rotateDecal(rotation,worldDy)/scale).xz*vec2(1.0,-1.0);
      vec4 decal=textureGrad(uDecalAlbedo,uv,dx,dy);
      float amount=decal.a;
      color=mix(color,pow(decal.rgb,vec3(2.2)),amount);
      vec3 detail=textureGrad(uDecalNormal,uv,dx,dy).rgb*2.0-1.0;
      vec3 tangent=normalize(vec3(normal.y,-normal.x,0.0));
      vec3 bitangent=cross(tangent,normal);
      normal=normalize(mix(normal,mat3(tangent,bitangent,normal)*detail,amount));
      vec3 response=textureGrad(uDecalReflectance,uv,dx,dy).rgb;
      float roughness=1.0-textureGrad(uDecalGloss,uv,dx,dy).r;
      reflectance=mix(reflectance,vec4(response,roughness),amount);
    }
  }
}
`;

class FieldDecalView {
  constructor(gl) {
    this.gl=gl;
  }

  texture(target) {
    const texture=this.gl.createTexture();
    this.gl.bindTexture(target,texture);
    return texture;
  }

  dataTexture(width,height,internal,layout,type,bytes) {
    const gl=this.gl,target=gl.TEXTURE_2D;
    const texture=this.texture(target);
    gl.texImage2D(target,0,internal,width,height,0,layout,type,bytes);
    gl.texParameteri(target,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
    gl.texParameteri(target,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
    return texture;
  }

  async load(rows) {
    const gl=this.gl,target=gl.TEXTURE_2D_ARRAY;
    this.placements=rows.map(row=>{
      const [x,,z]=row.slice(0,3).map(n=>n/100);
      const radius=Math.hypot(...row.slice(7,10))/200;
      return {x,z,radius};
    });
    const grid=this.placementGrid(new Set());
    const metadata=new Float32Array(Math.max(1,rows.length)*12);
    for (const [id,row] of rows.entries()) {
      const [x,y,z]=row.slice(0,3).map(n=>n/100);
      const [qx,qy,qz,qw]=row.slice(3,7);
      const length=Math.hypot(qx,qy,qz,qw);
      const [sx,sy,sz]=row.slice(7,10).map(n=>n/100);
      metadata.set([x,y,z,row[10],-qx/length,-qy/length,-qz/length,qw/length,sx,sy,sz,0],id*12);
    }
    this.lookup=this.dataTexture(128,64,gl.RGBA16UI,gl.RGBA_INTEGER,gl.UNSIGNED_SHORT,grid);
    this.info=this.dataTexture(3,Math.max(1,rows.length),gl.RGBA32F,gl.RGBA,gl.FLOAT,metadata);
    this.arrays=[];
    for(let channel=0;channel<4;channel++){
      const texture=this.texture(target);
      this.arrays.push(texture);
      gl.texStorage3D(target,11,gl.RGBA8,1024,1024,3);
      gl.texParameteri(target,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
      gl.texParameteri(target,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
      gl.texParameteri(target,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);
      gl.texParameteri(target,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
      for(let slice=0;slice<3;slice++){
        const res=await fetch(`/api/field-scene/decal/${channel}/${slice}`);
        if(!res.ok)throw Error('无法读取原版贴花材质');
        const image=await createImageBitmap(await res.blob(),{colorSpaceConversion:'none'});
        gl.bindTexture(target,texture);
        gl.texSubImage3D(target,0,0,0,slice,1024,1024,1,gl.RGBA,gl.UNSIGNED_BYTE,image);
        image.close();
      }
      gl.generateMipmap(target);
      if(gl.getError()!==gl.NO_ERROR)throw Error('无法载入原版贴花材质');
    }
    return this;
  }

  placementGrid(hidden) {
    const grid=new Uint16Array(64*64*8);
    for (const [id,{x,z,radius}] of this.placements.entries()) {
      if(hidden.has(id))continue;
      const x0=Math.max(0,Math.floor((x-radius)/32)), x1=Math.min(63,Math.floor((x+radius)/32));
      const z0=Math.max(0,Math.floor((z-radius)/32)), z1=Math.min(63,Math.floor((z+radius)/32));
      for(let j=z0;j<=z1;j++)for(let i=x0;i<=x1;i++){
        const start=(j*64+i)*8;
        let slot=start;
        while(slot<start+8 && grid[slot])slot++;
        if(slot===start+8)throw Error('同一范围的原版贴花超过八层');
        grid[slot]=id+1;
      }
    }
    return grid;
  }

  filterPlacements(edited) {
    const hidden=new Set();
    if(edited)for(const [id,{x,z,radius}] of this.placements.entries()){
      const steps=Math.max(1,Math.ceil(2*radius/2.5));
      if(steps>128)continue;
      let contained=true;
      for(let row=0;row<=steps&&contained;row++)for(let col=0;col<=steps;col++){
        if(!edited(x-radius+2*radius*col/steps,z-radius+2*radius*row/steps)){contained=false;break;}
      }
      if(contained)hidden.add(id);
    }
    const key=[...hidden].join(',');
    if(key===(this.hiddenKey??''))return;
    const gl=this.gl;
    gl.activeTexture(gl.TEXTURE9);
    gl.bindTexture(gl.TEXTURE_2D,this.lookup);
    gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,128,64,gl.RGBA_INTEGER,gl.UNSIGNED_SHORT,this.placementGrid(hidden));
    this.hiddenKey=key;
  }

  bind() {
    const gl=this.gl;
    gl.activeTexture(gl.TEXTURE9);
    gl.bindTexture(gl.TEXTURE_2D,this.lookup);
    gl.activeTexture(gl.TEXTURE10);
    gl.bindTexture(gl.TEXTURE_2D,this.info);
    this.arrays.forEach((texture,index)=>{
      gl.activeTexture(gl.TEXTURE11+index);
      gl.bindTexture(gl.TEXTURE_2D_ARRAY,texture);
    });
  }
}
