// The 3D glass of the Library: one sphere mesh and two small programs, for any WebGL2 context. Shared by the phone
// app and by bake.js. The caller owns layout, textures' lifetime and the frame clock.

/** Closed indexed unit sphere (data pack 5.2). */
export function sphereMesh(n = 48) {
  const m = n / 2, p = new Float32Array((m + 1) * (n + 1) * 3), idx = new Uint16Array(6 * n * (m - 1));
  let k = 0;
  for (let j = 0; j <= m; j++) for (let i = 0; i <= n; i++) {
    const t = Math.PI * j / m, a = 2 * Math.PI * i / n, h = j * (n + 1) + i;
    p[3 * h] = Math.sin(t) * Math.cos(a); p[3 * h + 1] = Math.sin(t) * Math.sin(a); p[3 * h + 2] = Math.cos(t);
    if (j < m && i < n) {
      if (j > 0) { idx[k++] = h; idx[k++] = h + n + 1; idx[k++] = h + 1; }
      if (j < m - 1) { idx[k++] = h + 1; idx[k++] = h + n + 1; idx[k++] = h + n + 2; }
    }
  }
  return { positions: p, indices: idx };
}

const ORB_VS = `#version 300 es
in vec3 p; uniform vec2 V; uniform vec2 C; uniform float R; out vec3 n;
void main(){ n = p; vec2 s = (C + vec2(p.x, -p.y) * R) / V * 2. - 1.; gl_Position = vec4(s.x, -s.y, -p.z * .5, 1.); }`;
const CAST_VS = `#version 300 es
in vec3 p; uniform vec2 V; uniform vec2 C; uniform float R; out vec2 q;
void main(){ q = p.xy * 2.; vec2 s = (C + q * R) / V * 2. - 1.; gl_Position = vec4(s.x, -s.y, .9, 1.); }`;

// Light on the rim: clockwise from 12 o'clock, bright at H and fading over the angle S behind it.
const RIM = `#version 300 es
precision highp float; in vec2 q; uniform float H, S; uniform vec4 K; out vec4 O;
void main(){ float r = length(q), d = mod(H - atan(q.x, -q.y), 6.2831853);
  O = vec4(K.rgb, 1.) * K.a * exp(-pow((r - .985) / .030, 2.)) * (1. - smoothstep(0., S, d) + smoothstep(6.05, 6.2831853, d)); }`;

export function makeGlass(gl, orbSource, castSource) {
  const own = [];
  const program = (v, f, names) => {
    const P = gl.createProgram();
    for (const [t, s] of [[gl.VERTEX_SHADER, v], [gl.FRAGMENT_SHADER, f]]) {
      const h = gl.createShader(t); gl.shaderSource(h, s); gl.compileShader(h);
      if (!gl.getShaderParameter(h, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error('shader: ' + gl.getShaderInfoLog(h));
      gl.attachShader(P, h); gl.deleteShader(h);
    }
    gl.bindAttribLocation(P, 0, 'p'); gl.linkProgram(P);
    if (!gl.getProgramParameter(P, gl.LINK_STATUS) && !gl.isContextLost()) throw new Error('program: ' + gl.getProgramInfoLog(P));
    own.push(() => gl.deleteProgram(P));
    return { P, u: Object.fromEntries(names.map(x => [x, gl.getUniformLocation(P, x)])) };
  };
  const O = program(ORB_VS, orbSource, ['V', 'C', 'R', 'M', 'T', 'A']), S = program(CAST_VS, castSource, ['V', 'C', 'R', 'A', 'W']), L = program(CAST_VS, RIM, ['V', 'C', 'R', 'H', 'S', 'K']);
  const vao = (data, index) => {
    const a = gl.createVertexArray(), b = gl.createBuffer(); gl.bindVertexArray(a);
    gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
    own.push(() => { gl.deleteBuffer(b); gl.deleteVertexArray(a); });
    if (index) { const i = gl.createBuffer(); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, i); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, index, gl.STATIC_DRAW); own.push(() => gl.deleteBuffer(i)); }
    return a;
  };
  const mesh = sphereMesh(), ball = vao(mesh.positions, mesh.indices), quad = vao(new Float32Array([-1, -1, 0, 1, -1, 0, -1, 1, 0, 1, 1, 0]));
  let W = 1, H = 1;
  return {
    triangles: mesh.indices.length / 3,
    texture(source) {
      const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.SRGB8_ALPHA8, gl.RGBA, gl.UNSIGNED_BYTE, source); gl.generateMipmap(gl.TEXTURE_2D);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      return t;
    },
    /** A frame: the canvas in device pixels and in layout units. */
    begin(pw, ph, w, h) {
      W = w; H = h;
      gl.viewport(0, 0, pw, ph); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT);
      gl.disable(gl.DEPTH_TEST); gl.enable(gl.CULL_FACE); gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    },
    /** The light and shadow under a ball. warm 0..1 turns the light amber while work runs. */
    cast(x, y, r, alpha, warm) {
      gl.useProgram(S.P); gl.uniform2f(S.u.V, W, H); gl.uniform2f(S.u.C, x, y); gl.uniform1f(S.u.R, r); gl.uniform1f(S.u.A, alpha); gl.uniform1f(S.u.W, warm);
      gl.disable(gl.CULL_FACE); gl.bindVertexArray(quad); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4); gl.enable(gl.CULL_FACE);
    },
    /** Light on the rim of a ball: head and span in radians, colour with its strength. */
    rim(x, y, r, head, span, colour) {
      gl.useProgram(L.P); gl.uniform2f(L.u.V, W, H); gl.uniform2f(L.u.C, x, y); gl.uniform1f(L.u.R, r); gl.uniform1f(L.u.H, head); gl.uniform1f(L.u.S, span); gl.uniform4f(L.u.K, ...colour);
      gl.disable(gl.CULL_FACE); gl.bindVertexArray(quad); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4); gl.enable(gl.CULL_FACE);
    },
    /** One ball, turned rx/ry degrees. */
    orb(tex, x, y, r, rx, ry, alpha) {
      const a = rx * Math.PI / 180, b = ry * Math.PI / 180, ca = Math.cos(a), sa = Math.sin(a), cb = Math.cos(b), sb = Math.sin(b);
      gl.useProgram(O.P); gl.uniform2f(O.u.V, W, H); gl.uniform2f(O.u.C, x, y); gl.uniform1f(O.u.R, r); gl.uniform1f(O.u.A, alpha);
      gl.uniformMatrix3fv(O.u.M, false, [cb, 0, -sb, sb * sa, ca, cb * sa, sb * ca, -sa, cb * ca]);
      gl.bindTexture(gl.TEXTURE_2D, tex); gl.bindVertexArray(ball); gl.drawElements(gl.TRIANGLES, mesh.indices.length, gl.UNSIGNED_SHORT, 0);
    },
    dispose() { own.splice(0).forEach(f => f()); },
  };
}
