#version 300 es
precision highp float;
// Under and around a ball: its soft shadow, the light it gathers onto the surface below, and a faint halo.
in vec2 q; uniform float A, W; out vec4 O;
void main(){
  vec2 a=(q-vec2(0.,1.10))/vec2(.62,.085); float s=.42*exp(-dot(a,a)*1.4);
  vec2 b=(q-vec2(.10,1.10))/vec2(.34,.04); float l=exp(-dot(b,b)*1.6);
  float halo=.05*exp(-pow(max(0.,length(q)/1.35-.62)/.16,2.));
  vec3 c=mix(vec3(.80),vec3(1.,.72,.30),W)*l*(.40+.25*W)+mix(vec3(.62),vec3(.97,.70,.35),W)*halo*(1.+W);
  O=vec4(c,clamp(s*(1.-l*.5),0.,1.))*A;
}
