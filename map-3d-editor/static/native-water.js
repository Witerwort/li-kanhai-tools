const nativeWaterVertex = `#version 300 es
layout(location=0) in vec3 aPosition;
uniform mat4 uProjection,uView;
out vec3 vPosition;
void main() {
  vPosition=aPosition;
  gl_Position=uProjection*uView*vec4(aPosition,1.0);
}`;

const nativeWaterFragment = `#version 300 es
precision highp float;
uniform highp sampler2DArray uRipple;
uniform highp sampler2D uGroundHeight;
uniform float uFrame,uFrames,uExposure;
uniform vec3 uEye;
in vec3 vPosition;
out vec4 color;
float bedHeight(vec2 world) {
  vec2 samplePoint=clamp(world/4.0,vec2(0.0),vec2(512.0));
  ivec2 p=min(ivec2(floor(samplePoint)),ivec2(511));
  vec2 t=samplePoint-vec2(p);
  float a=texelFetch(uGroundHeight,p,0).r;
  float b=texelFetch(uGroundHeight,p+ivec2(1,0),0).r;
  float c=texelFetch(uGroundHeight,p+ivec2(0,1),0).r;
  float d=texelFetch(uGroundHeight,p+ivec2(1,1),0).r;
  if(t.x+t.y<=1.0)return a+(b-a)*t.x+(c-a)*t.y;
  return d+(c-d)*(1.0-t.x)+(b-d)*(1.0-t.y);
}
void main() {
  float depth=vPosition.y-bedHeight(vPosition.xz);
  if(depth<=0.0)discard;
  vec2 space=vPosition.xz/30.0;
  vec2 first=texture(uRipple,vec3(space,uFrame)).rg*2.0-1.0;
  vec2 second=texture(uRipple,vec3(space.yx*0.72,mod(uFrame+37.0,uFrames))).gr*2.0-1.0;
  vec2 ripple=(first+second)*0.21;
  vec3 normal=normalize(vec3(ripple.x,1.0,ripple.y));
  vec3 eye=normalize(uEye-vPosition);
  vec3 sun=${fieldSunDirection};
  float fresnel=0.05+0.75*pow(1.0-max(dot(normal,eye),0.0),4.0);
  float gloss=pow(max(dot(normal,normalize(sun+eye)),0.0),46.0);
  vec3 water=mix(vec3(0.15,0.17,0.10),vec3(0.45,0.46,0.40),fresnel);
  water+=vec3(0.32,0.31,0.25)*gloss;
  float bank=(1.0-smoothstep(0.06,0.65,depth))*(0.45+0.55*first.x*first.x);
  water=mix(water,vec3(0.64,0.61,0.43),bank);
  color=vec4(water*sqrt(uExposure),mix(0.35,0.91,smoothstep(0.0,0.9,depth)));
}`;

class NativeWaterView {
  constructor(gl, program) {
    this.gl=gl;
    this.program=program;
    this.buffer=gl.createBuffer();
    this.vao=gl.createVertexArray();
    gl.bindVertexArray(this.vao);
    gl.bindBuffer(gl.ARRAY_BUFFER,this.buffer);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0,3,gl.FLOAT,false,12,0);
    gl.bindVertexArray(null);
    const names=['uProjection','uView','uRipple','uGroundHeight','uExposure','uEye','uFrame','uFrames'];
    this.uniforms=Object.fromEntries(names.map(name=>[name,gl.getUniformLocation(program,name)]));
  }

  updateTerrain(vertices,size) {
    const gl=this.gl;
    this.ground ??= gl.createTexture();
    const samples=new Float32Array(size*size);
    for(let i=0;i<samples.length;i++)samples[i]=vertices[i*8+1];
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(gl.TEXTURE_2D,this.ground);
    gl.texImage2D(gl.TEXTURE_2D,0,gl.R32F,size,size,0,gl.RED,gl.FLOAT,samples);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
  }

  async load({size,frames,levels}) {
    const gl=this.gl,target=gl.TEXTURE_2D_ARRAY;
    const dxt=gl.getExtension('WEBGL_compressed_texture_s3tc');
    if (!dxt || frames>gl.getParameter(gl.MAX_ARRAY_TEXTURE_LAYERS)) return false;
    this.frames=frames;
    this.texture=gl.createTexture();
    gl.bindTexture(target,this.texture);
    gl.texParameteri(target,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(target,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
    gl.texParameteri(target,gl.TEXTURE_MAX_LEVEL,levels-1);
    for (let level=0;level<levels;level++) {
      const res=await fetch('/api/field-scene/water/'+level);
      if (!res.ok) throw Error('无法读取原版水波纹理');
      const pixels=new Uint8Array(await res.arrayBuffer());
      const side=size>>level;
      if (pixels.byteLength!==Math.max(1,side/4)**2*16*frames) throw Error('水波纹理长度不正确');
      gl.bindTexture(target,this.texture);
      gl.compressedTexImage3D(target,level,dxt.COMPRESSED_RGBA_S3TC_DXT5_EXT,side,side,frames,0,pixels);
      if (gl.getError()!==gl.NO_ERROR) throw Error('无法上传原版水波纹理');
    }
    return true;
  }

  draw(vertices,projection,view,eye,exposure) {
    const gl=this.gl,u=this.uniforms;
    gl.useProgram(this.program);
    gl.uniformMatrix4fv(u.uProjection,false,projection);
    gl.uniformMatrix4fv(u.uView,false,view);
    gl.uniform3fv(u.uEye,eye);
    gl.uniform1f(u.uExposure,exposure);
    gl.uniform1f(u.uFrames,this.frames);
    gl.uniform1f(u.uFrame,Math.floor(performance.now()/80)%this.frames);
    gl.uniform1i(u.uRipple,0);
    gl.uniform1i(u.uGroundHeight,1);
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(gl.TEXTURE_2D,this.ground);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D_ARRAY,this.texture);
    gl.bindVertexArray(this.vao);
    if (this.vertices!==vertices) {
      gl.bindBuffer(gl.ARRAY_BUFFER,this.buffer);
      gl.bufferData(gl.ARRAY_BUFFER,vertices,gl.STATIC_DRAW);
      this.vertices=vertices;
    }
    gl.drawArrays(gl.TRIANGLES,0,vertices.length/3);
    gl.bindVertexArray(null);
  }
}
