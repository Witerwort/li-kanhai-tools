const fieldSunDirection='normalize(vec3(-0.56,0.51,-0.65))';
const fieldModelVertex = `#version 300 es
precision highp float;
layout(location=0) in vec3 aPosition;
layout(location=1) in vec3 aNormal;
layout(location=2) in vec2 aUv;
layout(location=3) in vec3 aOrigin;
layout(location=4) in vec4 aRotation;
layout(location=5) in vec3 aScale;
uniform mat4 uProjection,uView;
uniform float uVerticalScale;
out vec2 vUv;
out vec3 vNormal,vPosition;
vec3 rotateVector(vec4 q, vec3 v) {
  return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}
void main() {
  vec4 rotation=normalize(aRotation);
  vec3 unit=vec3(0.01,uVerticalScale,0.01);
  vPosition=aOrigin+rotateVector(rotation,aPosition*aScale)*unit;
  vNormal=normalize(rotateVector(rotation,aNormal/aScale)/unit);
  vUv=aUv;
  gl_Position=uProjection*uView*vec4(vPosition,1.0);
}`;

const fieldModelFragment = `#version 300 es
precision highp float;
in vec2 vUv;
in vec3 vNormal,vPosition;
uniform sampler2D uAlbedo,uNormal,uReflectance,uOpacity;
uniform float uExposure;
out vec4 color;
void main() {
  vec4 albedo=texture(uAlbedo,vUv);
  if(albedo.a*texture(uOpacity,vUv).r<0.46) discard;
  vec3 normal=normalize(vNormal);
  vec3 dpdx=dFdx(vPosition),dpdy=dFdy(vPosition);
  vec2 duvdx=dFdx(vUv),duvdy=dFdy(vUv);
  vec3 sideX=cross(dpdy,normal)*duvdx.x+cross(normal,dpdx)*duvdy.x;
  vec3 sideY=cross(dpdy,normal)*duvdx.y+cross(normal,dpdx)*duvdy.y;
  float normalizer=inversesqrt(max(max(dot(sideX,sideX),dot(sideY,sideY)),1e-12));
  vec3 materialNormal=texture(uNormal,vUv).rgb*2.0-1.0;
  normal=normalize(mat3(sideX*normalizer,sideY*normalizer,normal)*materialNormal);
  vec3 sun=${fieldSunDirection};
  float daylight=max(dot(normal,sun),0.0);
  vec4 reflectance=texture(uReflectance,vUv);
  vec3 lit=pow(albedo.rgb,vec3(2.2))*(0.72+0.48*daylight)
      +0.04*reflectance.rgb*pow(daylight,mix(25.0,3.0,reflectance.a));
  color=vec4(pow(lit*uExposure,vec3(1.0/2.2)),1.0);
}`;

const facilityMeshes = {
  15:'obj-mc01-prefecture-nm-001',
  16:'obj-mc01-m-city-a-nm-001',
  17:'obj-mc01-gate-nm-001',
  18:'obj-mc01-port-nm-001'
};

class FieldSceneView {
  constructor(gl, projectionProgram, redraw) {
    this.gl = gl;
    this.program = projectionProgram;
    this.redraw = redraw;
    this.meshes = new Map();
    this.images = new Map();
    this.loading = new Set();
    this.failed = new Set();
    this.textureUnits = [1,3,2,5];
    this.defaultTextures = [
      this.pixel([255,255,255,255]),
      this.pixel([128,128,255,255]),
      this.pixel([0,0,0,255]),
      this.pixel([255,255,255,255])
    ];
    const names = ['uProjection','uView','uVerticalScale','uExposure',
      'uAlbedo','uNormal','uReflectance','uOpacity'];
    this.uniforms = Object.fromEntries(names.map(name => [name,gl.getUniformLocation(this.program,name)]));
  }

  pixel(rgba) {
    const gl = this.gl, target=gl.TEXTURE_2D, texture=gl.createTexture();
    gl.bindTexture(target, texture);
    gl.texImage2D(target,0,gl.RGBA8,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(rgba));
    gl.texParameteri(target,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
    gl.texParameteri(target,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
    return texture;
  }

  async init(api, data, center) {
    const scene = await api('/api/field-scene');
    this.rockMeshes=new Set(Object.entries(scene.models)
      .filter(([name])=>/^obj-(cliff|mt)/.test(name)).map(([,id])=>id));
    const groups = [];
    const add = (type, bucket) => {
      for (const [ordinal, rows] of Object.entries(bucket)) {
        groups.push({type, ordinal:Number(ordinal), rows});
      }
    };
    add('props',scene.static);
    add('plants',scene.plants);
    this.groups = groups;
    this.models = scene.models;
    this.center = center;
    this.updateFacilities(data);
    return {water:scene.water,decals:scene.decals};
  }

  updateFacilities(data, edits=new Map()) {
    this.groups=this.groups.filter(group=>group.type!=='facilities');
    const facilities = {};
    const at=(x,y)=>edits.get(`${x},${y}`);
    for (const region of data.regions) {
      const [x,z] = region.center;
      const terrain = at(x,z)?.terrain??data.terrain[z][x];
      const model = this.models[facilityMeshes[terrain]];
      if (typeof model !== 'number' || (at(x,z)?.area??data.area[z][x]) !== region.id) continue;
      const points = [];
      if (terrain === 17 || terrain === 18) {
        // Gate wall direction comes from the long axis of its footprint.
        // For a port use the position of water around the center.
        for (let dy=-2;dy<=2;dy++) for (let dx=-2;dx<=2;dx++) {
          if (!(dx || dy)) continue;
          const tx=x+dx,tz=z+dy;
          const kind=at(tx,tz)?.terrain??data.terrain[tz]?.[tx];
          if ((terrain===17 && kind===17 && (at(tx,tz)?.area??data.area[tz]?.[tx])===region.id)
              || (terrain===18 && [12,13,14,21,24].includes(kind))) points.push([tx,tz]);
        }
      }
      facilities[model] ??= [];
      facilities[model].push({tile:region.center, terrain, points});
    }
    for (const [ordinal, rows] of Object.entries(facilities)) {
      this.groups.push({type:'facilities',ordinal:Number(ordinal),rows});
    }
  }

  facilityAngle(item, x, z) {
    if (!item.points.length) return 0;
    const points = item.points.map(point => {
      const [px,pz] = this.center(...point);
      return [px-x,pz-z];
    });
    if (item.terrain===17) {
      const xx=points.reduce((sum,[u])=>sum+u*u,0);
      const zz=points.reduce((sum,[,v])=>sum+v*v,0);
      const xz=points.reduce((sum,[u,v])=>sum+u*v,0);
      return -0.5*Math.atan2(2*xz,xx-zz);
    }
    const sx=points.reduce((sum,[u])=>sum+u,0);
    const sz=points.reduce((sum,[,v])=>sum+v,0);
    return Math.atan2(sx,sz);
  }

  async fetchTexture(key) {
    const url = '/api/field-scene/texture/'+key.join('/');
    const response = await fetch(url);
    if (!response.ok) throw Error('无法读取模型原版贴图');
    const gl=this.gl, target=gl.TEXTURE_2D;
    const image = await createImageBitmap(await response.blob(),{colorSpaceConversion:'none'});
    const texture=gl.createTexture();
    gl.bindTexture(target,texture);
    gl.texImage2D(target,0,gl.RGBA8,gl.RGBA,gl.UNSIGNED_BYTE,image);
    image.close();
    gl.texParameteri(target,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(target,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.generateMipmap(target);
    return texture;
  }

  loadTexture(key) {
    const id = key.join('/');
    if (!this.images.has(id)) this.images.set(id,this.fetchTexture(key));
    return this.images.get(id);
  }

  async loadMesh(ordinal) {
    const gl=this.gl;
    const response=await fetch('/api/field-scene/mesh/'+ordinal);
    if(!response.ok) throw Error('无法读取原版模型');
    const bytes=await response.arrayBuffer();
    const length=new DataView(bytes).getUint32(0,true);
    const header=JSON.parse(new TextDecoder().decode(new Uint8Array(bytes,4,length)));
    const vertexStart=4+length;
    const indexStart=vertexStart+header.vertices*8*4;
    if(indexStart+header.indices*4!==bytes.byteLength) throw Error('模型顶点或索引长度不符');
    const draws=[];
    for (const [first,count,material] of header.submeshes) {
      const slots=await Promise.all(this.textureUnits.map((semantic,index)=>
        material[semantic] ? this.loadTexture(material[semantic]) : this.defaultTextures[index]));
      draws.push({first,count,slots});
    }

    const vao=gl.createVertexArray(), vertexBuffer=gl.createBuffer();
    const indexBuffer=gl.createBuffer(), instances=gl.createBuffer();
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER,vertexBuffer);
    gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(bytes,vertexStart,header.vertices*8),gl.STATIC_DRAW);
    for (const [location,width,offset] of [[0,3,0],[1,3,12],[2,2,24]]) {
      gl.enableVertexAttribArray(location);
      gl.vertexAttribPointer(location,width,gl.FLOAT,false,32,offset);
    }
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,indexBuffer);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,new Uint32Array(bytes,indexStart,header.indices),gl.STATIC_DRAW);
    gl.bindBuffer(gl.ARRAY_BUFFER,instances);
    for (const [location,width,offset] of [[3,3,0],[4,4,12],[5,3,28]]) {
      gl.enableVertexAttribArray(location);
      gl.vertexAttribPointer(location,width,gl.FLOAT,false,40,offset);
      gl.vertexAttribDivisor(location,1);
    }
    gl.bindVertexArray(null);
    const result={vao,instances,draws,header};
    this.meshes.set(ordinal,result);
    return result;
  }

  request(ordinal) {
    if (this.loading.size>=5 || this.loading.has(ordinal) || this.failed.has(ordinal)) return;
    this.loading.add(ordinal);
    this.loadMesh(ordinal).catch(error=>{
      this.failed.add(ordinal);
      console.error(error);
    }).finally(()=>{
      this.loading.delete(ordinal);
      requestAnimationFrame(this.redraw);
    });
  }

  setCamera(projection, view, vertical, exposure) {
    const gl=this.gl;
    const uniforms=this.uniforms;
    gl.useProgram(this.program);
    gl.uniformMatrix4fv(uniforms.uProjection,false,projection);
    gl.uniformMatrix4fv(uniforms.uView,false,view);
    gl.uniform1f(uniforms.uVerticalScale,vertical);
    gl.uniform1f(uniforms.uExposure,exposure);
    for (const [index,name] of ['uAlbedo','uNormal','uReflectance','uOpacity'].entries()) {
      gl.uniform1i(uniforms[name],index);
    }
  }

  drawMesh(model, rows) {
    const gl=this.gl;
    gl.bindVertexArray(model.vao);
    gl.bindBuffer(gl.ARRAY_BUFFER,model.instances);
    gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(rows),gl.DYNAMIC_DRAW);
    for (const draw of model.draws) {
      draw.slots.forEach((texture,index)=>{
        gl.activeTexture(gl.TEXTURE0+index);
        gl.bindTexture(gl.TEXTURE_2D,texture);
      });
      gl.drawElementsInstanced(gl.TRIANGLES,draw.count,gl.UNSIGNED_INT,draw.first*4,rows.length/10);
    }
    gl.bindVertexArray(null);
  }

  draw(projection, view, camera, visible, terrain, exposure) {
    const vertical=terrain.vertical;
    this.setCamera(projection,view,vertical,exposure);
    const far=camera.radius*1.35+80;
    for (const group of this.groups) {
      if (!visible[group.type] || (group.type==='plants' && camera.radius>485)) continue;
      const rows=[];
      for (const item of group.rows) {
        let x,z,y,quat,scale;
        if (group.type==='facilities') {
          [x,z]=this.center(...item.tile);
        } else {
          x=item[0]/100;
          z=item[group.type==='props'?2:1]/100;
        }
        if ((x-camera.x)**2+(z-camera.z)**2>far*far) continue;
        const kind=terrain.classAt?.(x,z);
        if(kind!=null && group.type!=='facilities') {
          const isWater=[12,13,14,21,24].includes(kind);
          const isMountain=[8,9,10,11,19,20].includes(kind);
          if(isWater || kind>=15 && kind<=18) continue;
          if(group.type==='props' && this.rockMeshes.has(group.ordinal) && !isMountain) continue;
          if(group.type==='plants' && [2,10,19,20,22,23].includes(kind)) continue;
        }
        if (group.type==='props') {
          y=kind!=null?terrain.heightAt(x,z):item[1]*vertical+terrain.changedHeight(x,z);
          quat=item.slice(3,7);
          scale=item.slice(7);
        } else {
          y=terrain.heightAt(x,z);
          const angle=group.type==='facilities'?this.facilityAngle(item,x,z):item[2];
          quat=[0,Math.sin(angle/2),0,Math.cos(angle/2)];
          const size=group.type==='facilities'?1:item[3];
          scale=[size,size,size];
        }
        rows.push(x,y,z,...quat,...scale);
      }
      if (!rows.length) continue;
      const model=this.meshes.get(group.ordinal);
      if (!model) {
        this.request(group.ordinal);
        continue;
      }
      this.drawMesh(model,rows);
    }
  }
}
