#version 300 es
precision highp float;
// The glass ball of the Library: clear, neutral glass without any tint, colour splitting or film. Every pixel is a ray:
// it bends into the ball (index 1.46), meets the plug-in's screen standing inside it, or leaves through the back; the
// room's white lights reflect from the skin and, smaller and upside down, from the back wall. The phone runs this file;
// library/glass/bake.js runs it to make the desktop's shared glass layer, and OrbOptics.Refract is its screen part for
// WPF, which has no 3D pixel shaders. All colour on the ball comes from the plug-in's own screen.
in vec3 n;             // the point on the unit sphere
uniform sampler2D T;   // the screen, square, sRGB
uniform float A;       // opacity of the whole ball
uniform mat3 M;        // how the ball is turned; the lights stay
out vec4 O;            // premultiplied sRGB
const float PLANE = -.22, SIZE = .60, IOR = 1.46;
float g(float x, float s){ x /= s; return exp(-x*x); }
float box(vec3 d, vec3 c, vec3 r, vec2 s, float f){
  vec3 u = cross(c, r); float z = dot(d, c); if (z <= 0.) return 0.;
  vec2 q = abs(vec2(dot(d, r), dot(d, u)) / z) - s; float e = length(max(q, 0.)) + min(max(q.x, q.y), 0.);
  return 1. - smoothstep(-f, f, e);
}
float env(vec3 d, float f){ // a dark studio: how much white light comes from a direction; f softens the lamps
  float c = mix(.016, .024, smoothstep(-.8, .7, d.y));
  c += .75 * pow(max(0., dot(d, normalize(vec3(-.30,-.92,-.10)))), 9.);
  c += .55 * pow(max(0., dot(d, normalize(vec3(-.96,-.20,-.25)))), 10.);
  c += .95 * pow(max(0., dot(d, normalize(vec3(.62,.72,-.35)))), 11.);
  vec3 w = normalize(vec3(-.62,.77,.06)), wr = normalize(vec3(.77,.62,0.));
  c += 9.8 * (.55 + .45 * smoothstep(-.3, .5, -dot(d, cross(w, wr)))) * box(d, w, wr, vec2(.46,.20), f);
  c += 6.2 * box(d, normalize(vec3(.96,-.02,-.30)), vec3(0.,1.,0.), vec2(.60,.05), f);
  c += 1.7 * box(d, normalize(vec3(.35,.90,-.45)), vec3(1.,0.,0.), vec2(.8,.07), f);
  return c;
}
void main(){
  // p.xy is linear across the screen, so the exact normal of the round ball follows from it, not from the facets
  float r = min(length(n.xy), .9999), z = sqrt(1. - r*r); vec3 N = vec3(n.xy, z), I = vec3(0.,0.,-1.); float ang = atan(N.y, N.x);
  float F = .04 + .96 * pow(1. - z, 5.);
  // the screen inside
  vec3 d = refract(I, N, 1. / IOR), o = N * M, v = d * M;
  vec2 q = (o + v * ((PLANE - o.z) / v.z)).xy / SIZE; float h = length(q), a = 1. - smoothstep(.86, 1.12, h);
  vec3 p = textureLod(T, vec2(.5 + .5*q.x, .5 - .5*q.y), max(0., log2(length(fwidth(q)) * .5 * float(textureSize(T, 0).x)) - .35) + 3. * smoothstep(.72, 1.05, h)).rgb;
  p *= (1. - .45 * pow(h, 3.)) * (.93 + .12 * N.y); p += p * p * .10;   // the glass absorbs, light falls from above
  // through the clear glass around it: the room behind
  vec3 e = N - 2. * dot(N, d) * d, x = refract(d, -e, IOR); if (dot(x, x) < .01) x = reflect(d, -e);
  float b = env(x, .40) * .42;
  vec3 c = mix(vec3(b), p + b * .06, a * .96);
  // back wall: the same lights again, small and upside down
  vec3 w = reflect(d, -e), e2 = e - 2. * dot(e, w) * w, y = refract(w, -e2, IOR);
  if (dot(y, y) > .01) c += env(y, .16) * .055 * (1. - F);
  // caustic: light focused low inside the ball
  c += g(r - .875 + .05 * cos(ang + 1.2), .050) * pow(max(0., cos(ang + 1.05)), 2.6) * .80;
  c += g(length(N.xy - vec2(.10,-.62)), .34) * .045;
  // the skin: a dark refracted band, then a hairline of light that is never even
  c *= 1. - .62 * g(r - .945, .030) * (.55 + .45 * cos(ang - 1.4));
  c += g(r - .980, .009) * (.18 + .95 * pow(.5 + .5 * cos(ang + .35), 3.) + .55 * pow(.5 + .5 * cos(ang - 2.5), 6.));
  c = c * (1. - F) + env(reflect(I, N), .045) * F * mix(1.6, .32, smoothstep(.75, 1., r));
  // bloom of the lights, so they glow instead of ending at an edge
  c += .18 * g(length((N.xy - vec2(-.46,.60)) * vec2(1.,1.1)), .22) + .75 * g(length(N.xy - vec2(.60,-.56)), .045);
  c = min(c / (1. + c * .10), vec3(1.));
  float lum = max(max(c.r, c.g), c.b), alpha = clamp(max(a * .96, max(.16 + .50 * pow(r, 5.), sqrt(lum))), 0., 1.);
  vec3 s = mix(c * 12.92, 1.055 * pow(max(c, 1e-5), vec3(1. / 2.4)) - .055, step(.0031308, c));
  float w1 = fwidth(length(n.xy)), edge = 1. - smoothstep(.9965 - 1.5 * w1, .9965, length(n.xy)); // softened inside the mesh outline
  O = vec4(min(s, vec3(alpha)), alpha) * A * edge;
}
