//! Рисунки, где цвет каждой точки считается по формуле: стекло, шёлк, чернила, хром, затмение, призма…
//! Между кадрами ничего не хранится: картинка зависит только от времени и звука.

use super::crew;
use super::pen::*;
use super::quad::{Q, between};
use std::f32::consts::{PI, TAU};

/// Умноженный цвет и прозрачность.
type P = [f32; 4];
/// Рисунок: сцена, x вправо, y вниз; короткая сторона картинки от −1 до 1.
pub type Dot = fn(&Scene, f32, f32) -> P;

/// Всё, что одно на кадр.
pub struct Scene<'a> {
    s: Loud,
    bands: &'a [f32],
    own: bool,
    lut: [C; 256],
    /// Спектр по кругу, зеркально слева и справа: басы внизу.
    ring: [f32; 256],
    asp: f32,
    /// Размер точки в единицах рисунка — для сглаженных краёв.
    dot: f32,
    chrome: Vec<[f32; 4]>,
    lava: Vec<[f32; 4]>,
    bokeh: Vec<[f32; 4]>,
}
struct Loud { time: f32, level: f32, bass: f32, mid: f32, high: f32, kick: f32 }

/// Убывание вроде e^−x без вызова exp.
#[inline(always)]
fn fall(x: f32) -> f32 {
    let q = 1.0 + x.max(0.0) * 0.25;
    1.0 / (q * q * q * q)
}
#[inline(always)]
fn len(x: f32, y: f32) -> f32 { (x * x + y * y).sqrt() }
#[inline(always)]
fn lit(d: &mut P, c: C, a: f32) {
    let a = a.max(0.0);
    for i in 0..3 { d[i] += c[i] * a; }
}
/// Плотный цвет поверх.
#[inline(always)]
fn over(d: &mut P, c: C, a: f32) {
    let a = a.clamp(0.0, 1.0);
    for i in 0..3 { d[i] = d[i] * (1.0 - a) + c[i] * a; }
    d[3] = d[3] * (1.0 - a) + a;
}

impl Scene<'_> {
    #[inline(always)]
    fn pal(&self, t: f32) -> C { self.lut[(t.clamp(0.0, 1.0) * 255.0) as usize & 255] }
    #[inline(always)]
    fn band(&self, u: f32) -> f32 {
        let f = 1.0 + u.clamp(0.0, 1.0) * 60.0;
        let i = f as usize;
        let k = f - i as f32;
        self.bands[i] + (self.bands[i + 1] - self.bands[i]) * k * k * (3.0 - 2.0 * k)
    }
    /// Спектр по углу: `a` — оборотов.
    #[inline(always)]
    fn round(&self, a: f32) -> f32 {
        let f = (a - whole(a) as f32) * 256.0;
        let i = f as usize & 255;
        let k = f - i as f32;
        self.ring[i] + (self.ring[(i + 1) & 255] - self.ring[i]) * k
    }
}

/// `cap` — сколько точек считать: плавным рисункам хватает малого, остальное дотянет растяжка.
pub fn paint(g: &mut G, one: Dot, cap: i32) {
    let (w, h) = (g.w, g.h);
    let k = (cap as f32 / (w * h) as f32).sqrt().min(1.0);
    let (sw, sh) = (((w as f32 * k) as usize).max(16).min(w), ((h as f32 * k) as usize).max(12).min(h));
    let half = sw.min(sh) as f32 * 0.5;
    let raw: [f32; 256] = std::array::from_fn(|i| {
        let a = (i as f32 / 256.0 - 0.25).rem_euclid(1.0); // 0 — внизу
        g.band((1.0 - (a - 0.5).abs() * 2.0) * 0.86)
    });
    let mut z = Scene {
        s: Loud { time: g.t, level: g.level, bass: g.bass, mid: g.mid, high: g.high, kick: g.kick },
        bands: &g.bands,
        own: g.own,
        lut: std::array::from_fn(|i| g.pal(i as f32 / 255.0)),
        ring: std::array::from_fn(|i| (0..7).map(|d| raw[(i + 253 + d) & 255] * [1.0, 2.0, 3.0, 4.0, 3.0, 2.0, 1.0][d]).sum::<f32>() / 16.0),
        asp: sw as f32 / sh as f32,
        dot: 1.0 / half,
        chrome: Vec::new(), lava: Vec::new(), bokeh: Vec::new(),
    };
    prepare(&mut z);
    if (sw, sh) == (w, h) {
        let mut px = std::mem::take(&mut g.px);
        spread(&mut px, w, h, half, &z, one);
        drop(z);
        g.px = px;
        return;
    }
    let mut small = vec![[0.0f32; 4]; sw * sh];
    spread(&mut small, sw, sh, half, &z, one);
    drop(z);
    stretch(&small, sw, sh, &mut g.px, w, h);
}

fn spread(px: &mut [P], w: usize, h: usize, half: f32, z: &Scene, one: Dot) {
    crew::rows(&mut px[..w * h], w, |j, row| {
        let y = (j as f32 + 0.5 - h as f32 * 0.5) / half;
        for (i, out) in row.iter_mut().enumerate() { *out = one(z, (i as f32 + 0.5 - w as f32 * 0.5) / half, y); }
    });
}

fn stretch(src: &[P], sw: usize, sh: usize, dst: &mut [P], w: usize, h: usize) {
    let at = |x: usize, n: usize, s: usize| {
        let f = ((x as f32 + 0.5) * s as f32 / n as f32 - 0.5).clamp(0.0, (s - 1) as f32);
        (f as usize, (f as usize + 1).min(s - 1), f - f.trunc())
    };
    let cols: Vec<(usize, usize, f32)> = (0..w).map(|x| at(x, w, sw)).collect();
    crew::rows(&mut dst[..w * h], w, |y, row| {
        let (j, j1, v) = at(y, h, sh);
        let (a, b, v) = (&src[j * sw..][..sw], &src[j1 * sw..][..sw], Q::all(v));
        for (out, &(i, i1, u)) in row.iter_mut().zip(&cols) {
            let u = Q::all(u);
            between(between(Q::of(&a[i]), Q::of(&a[i1]), u), between(Q::of(&b[i]), Q::of(&b[i1]), u), v).put(out);
        }
    });
}

fn prepare(z: &mut Scene) {
    let t = z.s.time;
    let (bass, kick, asp) = (z.s.bass, z.s.kick, z.asp);
    z.chrome = (0..7).map(|i| {
        let f = i as f32;
        let v = z.band(f / 7.0 * 0.8 + 0.04);
        let a = t * (0.28 + f * 0.05) * if i % 2 == 0 { 1.0 } else { -1.0 } + f * 0.9;
        let far = if i == 0 { 0.12 } else { 0.40 + 0.16 * sin(t * 0.5 + f * 2.1) + kick * 0.10 };
        [cos(a) * far * asp.clamp(1.0, 1.7), sin(a * 1.13) * far, 0.15 + v * 0.20 + if i == 0 { bass * 0.12 } else { 0.0 }, f / 6.0]
    }).collect();
    z.lava = (0..9).map(|i| {
        let f = i as f32;
        let v = z.band(f / 9.0 * 0.8);
        // капли всплывают, остывают и тонут
        let y = sin(t * (0.16 + 0.05 * (f * 1.7).fract()) + f * 2.3);
        let x = (hash(i, 3) * 2.0 - 1.0) * (asp * 0.72).min(1.25) + sin(t * 0.21 + f * 1.4) * 0.16;
        [x, y * 0.92, 0.145 + 0.07 * hash(i, 5) + v * 0.15 + kick * 0.012, f / 8.0]
    }).collect();
    z.bokeh = (0..26).map(|i| {
        let (a, b, c) = (hash(i, 3), hash(i, 7), hash(i, 11));
        let x = ((a + t * (0.006 + b * 0.012)).fract() * 2.4 - 1.2) * asp;
        let y = (b + t * (0.010 + c * 0.014)).fract() * -2.6 + 1.3;
        let v = z.band(c * 0.9);
        [x + sin(t * 0.3 + a * 9.0) * 0.06, y, 0.06 + c * c * 0.24 + v * 0.06, 0.12 + v * 0.55 + v * v * 0.55]
    }).collect();
}

// ------------------------------------------------------------------ рисунки

pub fn glass_orb(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let turn = y.atan2(x) / TAU;
    let edge = 0.55 * (1.0 + s.bass * 0.14 + s.kick * 0.05) + z.round(turn) * 0.12 + sin(turn * TAU * 3.0 + t) * 0.008;
    let d = r / edge;
    let mut o: P = [0.0; 4];
    if d < 1.0 {
        let up = (1.0 - d * d).sqrt();
        let (nx, ny) = (x / edge, y / edge);
        let bend = 0.45 + 0.75 * (1.0 - up); // у края стекло сжимает картинку сильнее
        let (qx, qy) = (nx * bend * 2.1, ny * bend * 2.1);
        let w = cloud(qx + t * 0.22, qy - t * 0.17);
        let v = cloud(qx + w * 2.4 - t * 0.11, qy + w * 1.9 + s.bass * 0.7);
        over(&mut o, z.pal(0.02).map(|c| c * 0.25), 0.72);
        lit(&mut o, z.pal((v * 1.5 - 0.25).clamp(0.05, 1.0)), (0.16 + step(0.34, 0.78, v) * (0.55 + s.level * 1.1)) * (0.55 + 0.45 * up));
        let rim = 1.0 - up;
        lit(&mut o, z.pal(0.9), rim * rim * rim * (0.75 + s.high * 0.8));
        // окно в комнате и свет, собранный внизу
        let (hx, hy) = (nx + 0.34 + ny * 0.25, ny + 0.50);
        lit(&mut o, WHITE, 0.62 * step(1.0, 0.0, len(hx * 2.5, hy * 5.2)));
        lit(&mut o, z.pal(0.75), (ny * 0.9 - 0.25).max(0.0) * d * (0.35 + s.bass));
    }
    let out = (r - edge) / z.dot;
    if out > -1.0 {
        let mut b: P = [0.0; 4];
        lit(&mut b, z.pal(0.55), fall((r - edge).max(0.0) * 9.0) * (0.22 + s.bass * 0.35 + s.kick * 0.35));
        let k = ((out + 1.0) * 0.5).clamp(0.0, 1.0);
        for i in 0..4 { o[i] = o[i] * (1.0 - k) + b[i] * k; }
    }
    o
}

pub fn silk(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time * 0.55);
    let (mut a, mut b) = (x * 0.75, y * 0.9);
    for i in 1..5 {
        let f = i as f32;
        a += 0.62 / f * sin(f * 1.55 * b + t * 0.7 + s.bass * 1.1 + f);
        b += 0.52 / f * sin(f * 1.35 * a - t * 0.55 + s.mid * 0.9 + f * 2.0);
    }
    let v = 0.5 + 0.5 * sin(a * 1.9 + b * 1.4);
    let fold = 0.5 + 0.5 * sin(a * 4.2 - b * 3.1 + t);
    let shine = fold * fold * fold * fold;
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.08 + v * 0.72), 0.06 + v * v * (0.24 + s.level * 0.85) + s.kick * 0.05);
    lit(&mut o, z.pal(0.95), shine * shine * (0.10 + s.high * 0.75 + s.level * 0.25) * (0.4 + v));
    o
}

pub fn ink(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x * 0.8, y);
    let w = cloud(x * 1.5 + t * 0.10, y * 1.5 - t * 0.13);
    let v = cloud(x * 1.9 + w * 2.8 - t * 0.07, y * 1.9 - w * 2.3 + t * 0.09);
    let grow = 0.30 + s.level * 0.42 + s.bass * 0.34 + s.kick * 0.10;
    let thick = (grow + (v - 0.5) * 1.5 - r * 0.92).clamp(0.0, 1.0);
    let vein = 1.0 - (v * 2.0 - 1.0).abs();
    let vein = vein * vein * vein;
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.10 + v * 0.85), step(0.0, 0.55, thick) * (0.30 + vein * 1.25) * (0.75 + s.level * 0.85));
    lit(&mut o, z.pal(0.98), step(0.35, 0.95, thick) * vein * vein * (0.2 + s.high));
    o
}

pub fn chrome(z: &Scene, x: f32, y: f32) -> P {
    let s = &z.s;
    let (mut f, mut gx, mut gy, mut tone) = (0.0f32, 0.0f32, 0.0f32, 0.0f32);
    for b in &z.chrome {
        let (dx, dy) = (x - b[0], y - b[1]);
        let q = 1.0 / (dx * dx + dy * dy + 0.0008);
        let k = b[2] * b[2] * q;
        f += k;
        gx -= 2.0 * dx * k * q;
        gy -= 2.0 * dy * k * q;
        tone += k * b[3];
    }
    let mut o: P = [0.0; 4];
    let tone = tone / f.max(1e-6);
    if f < 1.0 {
        lit(&mut o, z.pal(0.35 + tone * 0.4), f * f * f * 0.42 * (0.4 + s.level));
    }
    let inside = ((f - 1.0) / (len(gx, gy) * z.dot).max(1e-4) + 0.5).clamp(0.0, 1.0);
    if inside > 0.0 {
        let tall = 1.0 - 1.0 / f.max(1.0);         // 0 у края, 1 на вершине
        let flat = (1.0 - tall).powf(1.4);
        let g = len(gx, gy).max(1e-5);
        let (nx, ny) = (-gx / g * -flat, -gy / g * -flat);
        // отражение: горизонт, полоса света сверху и тёмная земля
        let e = ny + nx * 0.25;
        let sky = step(-0.05, -0.95, e);
        let strip = step(0.16, 0.0, (e + 0.42).abs());
        let mut c = z.pal(0.12 + tone * 0.35).map(|v| v * 0.24);
        let hue = z.pal(0.35 + tone * 0.6);
        for i in 0..3 { c[i] += hue[i] * (sky * 0.85 + step(0.25, 0.9, e) * 0.35) + strip * (0.55 + s.high * 0.4) + flat * flat * flat * hue[i] * 0.55; }
        over(&mut o, c, inside);
    }
    o
}

pub fn nebula(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time * 0.5);
    let (ca, sa) = (cos(t * 0.05), sin(t * 0.05));
    let (a, b) = (x * ca - y * sa, x * sa + y * ca);
    let w = cloud(a * 1.2 + t * 0.06, b * 1.2);
    let v = cloud(a * 1.7 + w * 1.7, b * 1.7 - w * 1.4 + t * 0.05);
    let dust = noise(a * 5.0 + w * 4.0, b * 5.0);
    let core = fall(len(x * 0.8, y * 1.15) * 2.2);
    let mut o: P = [0.0; 4];
    let cloudy = step(0.38, 0.86, v);
    lit(&mut o, z.pal(0.12 + v * 0.7), cloudy * (0.22 + s.level * 0.95) * (0.72 + dust * 0.4));
    lit(&mut o, z.pal(0.88), core * (0.12 + s.bass * 0.85 + s.kick * 0.2) * (0.5 + v));
    // звёзды: в клетке не больше одной, мерцают от верхов
    let (gx, gy) = (a * 17.0, b * 17.0);
    let (i, j) = (whole(gx), whole(gy));
    let h = hash(i, j);
    if h > 0.86 {
        let (px, py) = (hash(i, j + 91) * 0.7 + 0.15, hash(i + 57, j) * 0.7 + 0.15);
        let d = len(gx - i as f32 - px, gy - j as f32 - py);
        let blink = 0.55 + 0.45 * sin(t * 6.0 + h * 90.0);
        lit(&mut o, WHITE, step(0.17, 0.0, d) * (h - 0.86) * 6.0 * (0.35 + s.high * 1.3 * blink) * (1.0 - cloudy * 0.5));
    }
    o
}

pub fn caustics(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time * 0.7 + z.s.bass * 0.35);
    let (px, py) = (x * 2.3 + 40.0, y * 2.3 + 40.0);
    let (px, py) = (px - 250.0, py - 250.0);
    let (mut a, mut b, mut c) = (px, py, 1.0f32);
    for n in 0..4 {
        let k = t * (1.0 - 3.5 / (n + 1) as f32);
        let (u, v) = (cos(k - a) + sin(k + b), sin(k - b) + cos(k + a));
        a = px + u;
        b = py + v;
        let (p, q) = (px * 0.005 / sin(a + k).abs().max(1e-3), py * 0.005 / cos(b + k).abs().max(1e-3));
        c += 1.0 / len(p, q).max(1e-3);
    }
    let c = (1.17 - (c * 0.25).max(0.0).powf(1.4)).abs();
    let v = c * c;
    let v = (v * v * v * v).min(1.4);
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.16), 0.10 + s.level * 0.22);
    lit(&mut o, z.pal(0.45 + v * 0.55), v * (0.30 + s.level * 1.1 + s.kick * 0.2));
    o
}

pub fn eclipse(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let turn = y.atan2(x) / TAU;
    let edge = 0.40 + s.bass * 0.025;
    let mut o: P = [0.0; 4];
    let h = (r - edge).max(0.0);
    let v = z.round(turn);
    // лучи короны: длина — громкость частоты, тонкие пряди медленно плывут
    let wisp = noise((turn + 1.0) * 46.0, r * 2.4 - t * 0.35) * 0.6 + noise((turn + 1.0) * 17.0 + 5.0, r * 1.3 - t * 0.2) * 0.4;
    let reach = 0.05 + v * 0.34 + s.kick * 0.05;
    lit(&mut o, z.pal(0.30 + v * 0.55), fall(h / reach * 1.7) * (0.25 + v * 0.95) * (0.35 + wisp * 1.15));
    lit(&mut o, z.pal(0.92), fall(h * 34.0) * (0.50 + s.level * 0.7));
    let a = t * 0.12 - 0.9;
    let gem = len(x - cos(a) * edge, y - sin(a) * edge);
    lit(&mut o, WHITE, fall(gem * 26.0) * (0.35 + s.kick * 0.9 + s.high * 0.5));
    let disc = ((edge - r) / z.dot + 0.5).clamp(0.0, 1.0);
    if disc > 0.0 {
        let near = step(edge * 0.80, edge, r);
        over(&mut o, z.pal(0.25).map(|c| c * (0.02 + near * near * 0.12)), disc);
    }
    o
}

pub fn planet(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let (cy, big) = (2.45, 2.0);
    let r = len(x * 0.9, y - cy);
    let h = r - big;
    let mut o: P = [0.0; 4];
    if h > 0.0 {
        let u = (x / z.asp).abs();
        let v = z.band(u * 0.85);
        // сияние над горизонтом: занавес высотой в громкость частоты
        let fold = 0.6 + 0.4 * noise(x * 5.0 + t * 0.35, t * 0.25) + 0.25 * noise(x * 16.0 - t * 0.5, 3.0);
        let tall = 0.08 + v * 0.95;
        lit(&mut o, z.pal(0.35 + (h / tall).min(1.0) * 0.5), fall(h / tall * 2.2) * step(0.0, 0.10, h) * v * fold * 0.95);
        lit(&mut o, z.pal(0.55), fall(h * 11.0) * (0.45 + s.bass * 0.9));
        lit(&mut o, WHITE, fall(h * 70.0) * (0.55 + s.kick * 0.4));
        let (gx, gy) = (x * 13.0 + t * 0.05, y * 13.0);
        let (i, j) = (whole(gx), whole(gy));
        let k = hash(i, j);
        if k > 0.88 {
            let d = len(gx - i as f32 - 0.5, gy - j as f32 - 0.5);
            lit(&mut o, WHITE, step(0.13, 0.0, d) * (k - 0.88) * 7.0 * (0.4 + s.high * (0.5 + 0.5 * sin(t * 5.0 + k * 200.0))));
        }
    } else {
        let deep = -h;
        let mut c = z.pal(0.08).map(|v| v * 0.16);
        // огни городов на ночной стороне
        let land = step(0.48, 0.62, cloud(x * 2.2 + t * 0.03, (y - cy) * 5.0));
        let spark = noise(x * 34.0 + t * 0.45, y * 60.0);
        let lamp = step(0.72, 0.95, spark) * land * (0.25 + s.mid * 1.5);
        let rim = z.pal(0.6);
        let gold = z.pal(0.95);
        for i in 0..3 { c[i] += rim[i] * fall(deep * 16.0) * (0.55 + s.bass * 0.4) + gold[i] * lamp * step(0.0, 0.15, deep); }
        over(&mut o, c, 1.0);
    }
    o
}

pub fn portal(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y).max(1e-3);
    let turn = y.atan2(x) / TAU + 1.0;
    let v = z.round(turn);
    let edge = 0.56 + s.bass * 0.07 + v * 0.09 + s.kick * 0.03;
    let mut o: P = [0.0; 4];
    let ring = (r - edge).abs();
    // огонь по кольцу закручен и рвётся наружу; шов по углу спрятан: шум берём по окружности
    let (ca, sa) = (cos(turn * TAU + r * 2.6 - t * 1.3), sin(turn * TAU + r * 2.6 - t * 1.3));
    let flame = cloud(ca * 2.6 + 9.0, sa * 2.6 + r * 5.0 - t * 1.1);
    let wide = 0.035 + v * 0.09 + flame * 0.09;
    lit(&mut o, z.pal(0.25 + flame * 0.6), fall(ring / wide * 2.0) * (0.35 + flame * 0.9 + v * 0.6));
    lit(&mut o, z.pal(1.0), fall(ring * 60.0) * (0.45 + s.level * 0.8));
    if r < edge {
        // глубина: спираль уходит к центру
        let deep = (r / edge).ln();
        let (cb, sb) = (cos(turn * TAU + deep * 1.8 + t * 0.5), sin(turn * TAU + deep * 1.8 + t * 0.5));
        let w = cloud(cb * 1.8 + deep * 2.2 + t * 0.9 + 20.0, sb * 1.8 + 20.0);
        let k = step(0.42, 0.85, w) * (r / edge).powf(0.7);
        lit(&mut o, z.pal(0.10 + w * 0.5), k * (0.20 + s.mid * 0.9));
        lit(&mut o, z.pal(0.9), fall(r * 9.0) * (0.10 + s.bass * 0.8));
    }
    o
}

pub fn stained(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let (gx, gy) = (x * 2.5 + 30.0, y * 2.5 + 30.0);
    let (i, j) = (whole(gx), whole(gy));
    let (mut near, mut next, mut id, mut dx, mut dy) = (9.0f32, 9.0f32, 0.0f32, 0.0f32, 0.0f32);
    for b in -1..=1 {
        for a in -1..=1 {
            let (h, k) = (hash(i + a, j + b), hash(i + a + 71, j + b - 13));
            let (px, py) = (a as f32 + 0.5 + 0.36 * sin(t * 0.5 + h * TAU), b as f32 + 0.5 + 0.36 * cos(t * 0.43 + k * TAU));
            let (ex, ey) = (px - (gx - i as f32), py - (gy - j as f32));
            let d = len(ex, ey);
            if d < near { (next, near, id, dx, dy) = (near, d, h, ex, ey); } else if d < next { next = d; }
        }
    }
    let v = z.band(id * 0.88);
    let seam = next - near;
    let glass = step(0.035, 0.10, seam);
    let bevel = step(0.26, 0.05, seam);
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.10 + id * 0.85), glass * (0.12 + v * 0.35 + v * v * 1.25 + s.kick * 0.05) * (1.15 - near * 0.7));
    // фаска ловит свет сверху слева
    let shine = ((dx + dy) / (near + 1e-3) * 0.5 + 0.35).max(0.0);
    lit(&mut o, z.pal(0.95), glass * bevel * shine * (0.10 + v * 0.7));
    o
}

pub fn liquid_bars(z: &Scene, x: f32, y: f32) -> P {
    let s = &z.s;
    let n = (z.asp * 6.4).clamp(6.0, 16.0) as i32;
    let pitch = 2.0 * z.asp / (n as f32 + 0.6);
    let u = x / pitch + n as f32 * 0.5;
    let me = whole(u);
    let rad = pitch * 0.33;
    let mut d = 9.0f32;
    let mut tone = 0.0;
    let mut best = 9.0f32;
    for k in me - 1..=me + 1 {
        if !(0..n).contains(&k) { continue; }
        let v = z.band((k as f32 + 0.5) / n as f32 * 0.9);
        let half = (v * 0.82 - rad * 0.4).max(0.0);
        let cx = (k as f32 + 0.5 - n as f32 * 0.5) * pitch;
        let e = len(x - cx, (y.abs() - half).max(0.0)) - rad * (0.62 + v * 0.45);
        // соседние столбики слипаются, как ртуть
        let q = 0.20 * pitch;
        let m = (0.5 + 0.5 * (d - e) / q).clamp(0.0, 1.0);
        d = d + (e - d) * m - q * m * (1.0 - m);
        if e < best { best = e; tone = k as f32 / (n - 1) as f32; }
    }
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.3 + tone * 0.5), fall(d.max(0.0) * 12.0) * (0.10 + s.level * 0.30));
    let inside = (-d / z.dot + 0.5).clamp(0.0, 1.0);
    if inside > 0.0 {
        let deep = (-d / rad).clamp(0.0, 1.0);
        let c = z.pal(0.14 + tone * 0.62 + (1.0 - y.abs()) * 0.12);
        let edge = (1.0 - deep) * (1.0 - deep);
        let fx = u - me as f32 - 0.5;
        let gloss = step(0.16, 0.0, (fx + 0.13).abs()) * step(0.05, 0.6, deep);
        let mut k = c.map(|v| v * (0.42 + deep * 0.34));
        for i in 0..3 { k[i] += edge * (0.22 + c[i] * 0.55) + gloss * 0.34; }
        over(&mut o, k, inside * 0.96);
    }
    o
}

pub fn prism(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let size = 0.46 + s.bass * 0.03;
    let (px, py) = (x + z.asp * 0.10, y - 0.06);
    // равносторонний треугольник: расстояние до ближней стороны
    let k = 3f32.sqrt();
    let side = |a: f32, b: f32| (b - size * 0.5).max((k * a.abs() - b) * 0.5 - size * 0.5);
    let d = side(px, py);
    let mut o: P = [0.0; 4];
    let (ax, ay) = (-size * 0.30, -0.06f32); // вход луча
    if px < ax {
        let beam = (py - ay - (px - ax) * -0.16).abs();
        lit(&mut o, WHITE, fall(beam * 60.0) * (0.45 + s.level * 0.9) + fall(beam * 12.0) * (0.05 + s.level * 0.22));
    }
    let bx = size * 0.27;
    if px > bx * 0.4 {
        let far = px - bx * 0.4 + 0.05;
        // веер: сверху верха, снизу басы — каждая полоса светит своей громкостью
        let slope = (py + 0.03) / far;
        let u = ((slope + 0.30) / 0.72 + 0.5 - 0.5 * 0.72).clamp(-0.2, 1.2);
        let edge = step(-0.02, 0.05, u) * step(1.02, 0.95, u);
        let v = z.band((1.0 - u.clamp(0.0, 1.0)) * 0.9);
        let ripple = 0.86 + 0.14 * sin(far * 26.0 - t * 7.0 + u * 9.0);
        lit(&mut o, z.pal(u.clamp(0.0, 1.0)), edge * (0.07 + v * 1.15 + s.kick * 0.06) * ripple * step(0.0, 0.12, far) * fall(far * 0.35));
    }
    if d < 0.0 {
        let g = z.pal(0.5);
        over(&mut o, g.map(|c| c * 0.07 + 0.015), 0.62);
        let inner = (py - ay * 0.6).abs();
        lit(&mut o, z.pal(0.8), fall(inner * 20.0) * step(ax, bx, px) * 0.24 * (0.3 + s.level));
        lit(&mut o, WHITE, step(-0.10, 0.0, d) * 0.10 * (1.0 - (py + size) * 0.6).max(0.0));
    }
    lit(&mut o, z.pal(0.92), fall(d.abs() * 70.0) * (0.42 + s.kick * 0.4 + s.level * 0.3) + fall(d.abs() * 14.0) * 0.07);
    o
}

pub fn record(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let big = 0.90;
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.5), fall((r - big).max(0.0) * 9.0) * (0.10 + s.bass * 0.5) * step(big - 0.02, big, r));
    let inside = ((big - r) / z.dot + 0.5).clamp(0.0, 1.0);
    if inside <= 0.0 { return o; }
    let a = y.atan2(x);
    let (label, hole) = (0.30, 0.022);
    let mut c = [0.030f32; 3];
    if r > label {
        let u = (big - r) / (big - label);
        let groove = 0.62 + 0.38 * sin(r * (150.0f32).min(1.4 / z.dot));
        // два световых клина стоят на месте, пластинка крутится под ними
        let (k, m) = (cos(a - 0.75).abs(), cos(a + 0.62).abs());
        let wedge = k.powi(18) + m.powi(28) * 0.55;
        let v = z.band((1.0 - u) * 0.9);
        let sweep = 0.62 + 0.38 * noise(cos(a - t * 2.6) * 3.0 + 9.0, sin(a - t * 2.6) * 3.0 + r * 7.0);
        let gap = 1.0 - step(0.012, 0.0, ((u * 5.0).fract() - 0.5).abs()) * 0.5;
        let hue = z.pal(0.15 + (1.0 - u) * 0.8);
        for i in 0..3 { c[i] += (wedge * (0.16 + s.level * 0.22) * groove + hue[i] * v * v * 1.15 * groove * sweep) * gap; }
    } else {
        let q = a - t * 2.6;
        let hue = z.pal(0.55);
        let dark = z.pal(0.2);
        let mark = step(0.02, 0.0, (r - label * 0.72).abs()) * step(0.2, 0.5, cos(q));
        let halfs = step(-0.02, 0.02, sin(q) * r);
        for i in 0..3 { c[i] = dark[i] * 0.55 * halfs + hue[i] * (1.0 - halfs) * 0.78 + mark * 0.7 + step(0.03, 0.0, label - r) * 0.12 + s.kick * 0.10 * hue[i]; }
        if r < hole + z.dot { let k = ((hole - r) / z.dot + 0.5).clamp(0.0, 1.0); c = c.map(|v| v * (1.0 - k)); }
    }
    over(&mut o, c, inside);
    o
}

pub fn halo(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let a = y.atan2(x);
    let parts = [s.bass, s.mid, s.level, s.high];
    let mut o: P = [0.0; 4];
    for (i, v) in parts.into_iter().enumerate() {
        let f = i as f32;
        let sway = sin(a * (2.0 + f) + t * (0.9 + f * 0.3) + f * 1.7) * 0.6 + sin(a * (3.0 + f) - t * (0.7 + f * 0.2)) * 0.4;
        let edge = 0.50 + f * 0.012 + sway * (0.025 + v * 0.20) + s.kick * 0.03;
        let d = (r - edge).abs();
        let c = z.pal(0.12 + f * 0.28);
        lit(&mut o, c, fall(d * (46.0 - v * 22.0)) * (0.30 + v * 0.95) + fall(d * 9.0) * (0.05 + v * 0.26));
        lit(&mut o, WHITE, fall(d * 150.0) * (0.08 + v * 0.42));
    }
    o
}

pub fn dunes(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let mut o: P = [0.0; 4];
    let sky = ((y + 1.0) * 0.5).clamp(0.0, 1.0);
    let (a, b) = (z.pal(0.10), z.pal(0.62));
    let mut c: C = std::array::from_fn(|i| a[i] * 0.22 * (1.0 - sky) + b[i] * sky * (0.30 + s.level * 0.30));
    let sun = len(x - z.asp * 0.28, y + 0.22);
    let big = 0.20 + s.bass * 0.05;
    let warm = z.pal(0.97);
    for i in 0..3 { c[i] += warm[i] * (((big - sun) / z.dot + 0.5).clamp(0.0, 1.0) * 0.85 + fall((sun - big).max(0.0) * 6.0) * (0.14 + s.bass * 0.45)); }
    for k in 0..6 {
        let f = k as f32;
        let n = noise(x * (1.1 + f * 0.35) + t * (0.02 + f * 0.035) + f * 13.0, f * 7.0) * 0.7 + noise(x * (3.3 + f * 0.8) + t * (0.06 + f * 0.10) + f * 5.0, f) * 0.3;
        let v = z.band((x / z.asp * 0.5 + 0.5) * 0.35 + f * 0.11);
        let top = 0.02 + f * 0.17 - n * (0.34 + f * 0.02) - v * (0.30 - f * 0.025);
        let m = ((y - top) / z.dot + 0.5).clamp(0.0, 1.0);
        if m <= 0.0 { continue; }
        let mist = 1.0 - f / 5.6;
        let p = z.pal(0.12 + mist * 0.5);
        let low = fall((y - top) * 5.0);
        let q: C = std::array::from_fn(|i| p[i] * (0.05 + mist * 0.40) + p[i] * low * 0.10 * (1.0 + v * 2.0));
        for i in 0..3 { c[i] = c[i] * (1.0 - m) + q[i] * m; }
        let crest = fall((y - top).max(0.0) * 40.0) * m;
        for i in 0..3 { c[i] += warm[i] * crest * (0.05 + v * 0.42) * mist; }
    }
    over(&mut o, c, 1.0);
    o
}

pub fn bokeh(z: &Scene, x: f32, y: f32) -> P {
    let s = &z.s;
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.2), 0.05 + s.bass * 0.16 * (0.5 + y * 0.5));
    lit(&mut o, z.pal(0.6), fall(len(x * 0.6, y - 1.1) * 1.6) * (0.10 + s.level * 0.55));
    for (i, b) in z.bokeh.iter().enumerate() {
        let d = len(x - b[0], y - b[1]) / b[2];
        if d > 1.05 { continue; }
        let soft = step(1.02, 0.90 - b[2] * 0.4, d);
        let ring = step(0.70, 0.95, d) * 0.5 + 0.5;
        lit(&mut o, z.pal(0.10 + hash(i as i32, 5) * 0.88), soft * ring * b[3] * 1.25);
    }
    o
}


/// Тяжёлая капля: круглая, с бликом, на ударе выбрасывает брызги.
pub fn blob(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let a = y.atan2(x);
    let turn = a / TAU;
    let v = z.round(turn + 0.02 * sin(t * 0.4));
    let edge = 0.40 * (1.0 + s.bass * 0.20 + s.kick * 0.07) + v * 0.24 + (sin(a * 3.0 + t * 1.1) * 0.6 + sin(a * 5.0 - t * 1.6) * 0.4) * (0.018 + s.level * 0.035);
    let mut d = r - edge;
    // капельки держатся на перемычках
    for k in 0..5 {
        let f = k as f32;
        let q = f * 1.2566 + t * (0.24 + f * 0.03);
        let far = 0.60 + 0.10 * sin(t * 0.7 + f * 2.0) + z.band(f * 0.17) * 0.22;
        let e = len(x - cos(q) * far, y - sin(q) * far) - (0.030 + z.band(f * 0.17 + 0.05) * 0.085);
        let m = (0.5 + 0.5 * (d - e) / 0.17).clamp(0.0, 1.0);
        d = d + (e - d) * m - 0.17 * m * (1.0 - m);
    }
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(0.45), fall(d.max(0.0) * 9.0) * (0.16 + s.bass * 0.42) * step(-0.02, 0.0, d));
    let inside = (-d / z.dot + 0.5).clamp(0.0, 1.0);
    if inside > 0.0 {
        let deep = (-d / 0.34).clamp(0.0, 1.0);
        let up = (1.0 - (1.0 - deep) * (1.0 - deep)).sqrt(); // высота купола
        let flat = 1.0 - up;
        let (nx, ny) = (x / r.max(1e-3) * flat, y / r.max(1e-3) * flat);
        let swirl = cloud(x * 2.4 + t * 0.25 + nx, y * 2.4 - t * 0.2 + ny);
        let day = (0.55 - ny * 0.75 - nx * 0.35).clamp(0.0, 1.3);
        let mut c = z.pal(0.10 + deep * 0.28 + swirl * 0.45).map(|v| v * (0.20 + day * 0.48 + s.level * 0.25));
        let rim = flat * flat * flat;
        let edge_c = z.pal(0.92);
        let spot = step(0.30, 0.0, len(x + 0.15 + ny * 0.2, (y + 0.21) * 1.9)) * 0.75;
        let back = (ny * 0.9 + nx * 0.4).max(0.0).powi(2) * 0.8;
        for i in 0..3 { c[i] += edge_c[i] * (rim * 0.75 + back) + spot; }
        over(&mut o, c, inside);
    }
    o
}

/// Плазма демосцены, но с рельефом: линии уровня и свет сбоку.
pub fn plasma(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time * 0.8);
    let f = |x: f32, y: f32| {
        let (cx, cy) = (x + 0.7 * sin(t * 0.31), y + 0.6 * cos(t * 0.43));
        let w = sin(x * 2.6 + t * 0.9) + sin((x * sin(t * 0.17) + y * cos(t * 0.23)) * 3.1 + t) + sin(len(cx, cy) * (4.2 + s.bass * 1.5) - t * 1.3) + sin(y * 2.2 - t * 0.6 + sin(x * 1.7 + t * 0.5) * (1.0 + s.mid));
        w * 0.125 + 0.5
    };
    let v = f(x, y);
    let (gx, gy) = (f(x + 0.03, y) - v, f(x, y + 0.03) - v);
    let light = (0.5 - (gx + gy) * 9.0).clamp(0.0, 1.0);
    let lines = (v * 9.0 + t * 0.15).fract();
    let edge = step(0.10, 0.0, lines.min(1.0 - lines));
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(v), (0.12 + s.level * 0.62) * (0.45 + light * 0.75));
    lit(&mut o, z.pal((v + 0.25).min(1.0)), edge * (0.07 + s.high * 0.40 + s.level * 0.22));
    lit(&mut o, WHITE, light.powi(9) * (0.03 + s.level * 0.22));
    o
}

/// Плазменный шар: нити тянутся из ядра к стеклу.
pub fn plasma_ball(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let big = 0.80;
    let mut o: P = [0.0; 4];
    if r > big + z.dot {
        lit(&mut o, z.pal(0.4), fall((r - big) * 11.0) * (0.10 + s.bass * 0.35));
        return o;
    }
    let inside = ((big - r) / z.dot + 0.5).clamp(0.0, 1.0);
    let q = r / big;
    let turn = y.atan2(x) / TAU + 1.0;
    let core = 0.13 + s.bass * 0.06;
    let mut hot = 0.0;
    let mut tone = 0.0;
    for k in 0..11 {
        let f = k as f32;
        let v = z.band(f / 11.0 * 0.85);
        let base = f / 11.0 + 0.055 * sin(t * (0.35 + 0.07 * f) + f * 2.4) + t * 0.012;
        // нить дрожит тем сильнее, чем дальше от ядра
        let wob = (noise(q * 5.0 - t * 1.6 + f * 9.0, t * 0.9 + f) - 0.5) * 0.115 * q + (noise(q * 15.0 - t * 3.4, f * 7.0 + t * 1.5) - 0.5) * 0.032 * q;
        let mut d = turn - base - wob;
        d -= (d + 0.5).floor();
        let d = d.abs() * TAU * r;
        let k = fall(d * 85.0) * 1.1 + fall(d * 15.0) * 0.17;
        let k = k * (0.10 + v * v * 1.45 + s.kick * 0.10) * step(core * 0.5, core * 1.3, r);
        hot += k;
        tone += k * (0.25 + f / 11.0 * 0.6);
        // пятно там, где нить касается стекла
        hot += fall(d * 16.0) * step(0.86, 1.0, q) * v * 0.45;
    }
    let c = z.pal((tone / hot.max(1e-4)).clamp(0.15, 1.0));
    over(&mut o, z.pal(0.05).map(|v| v * 0.10), inside * 0.80);
    lit(&mut o, c, hot * inside);
    lit(&mut o, WHITE, (hot - 0.75).max(0.0) * 0.55 * inside);
    lit(&mut o, z.pal(0.75), fall((r - core).max(0.0) * 13.0) * (0.35 + s.bass * 0.9) * inside);
    if r < core { let n = 1.0 - r / core; over(&mut o, z.pal(0.9).map(|v| v * (0.55 + n * 0.75)), ((core - r) / z.dot).clamp(0.0, 1.0)); }
    let rim = q.powi(9);
    lit(&mut o, z.pal(0.6), rim * (0.30 + s.level * 0.5) * inside);
    lit(&mut o, WHITE, 0.34 * step(1.0, 0.0, len((x + 0.30 + y * 0.3) * 3.2, (y + 0.50) * 6.4)) * inside);
    lit(&mut o, WHITE, 0.10 * step(0.05, 0.0, (q - 0.93).abs()) * step(0.2, 0.9, y / big) * inside);
    o
}

/// Занавесы сияния над озером: складки, лучи вверх, отражение.
pub fn aurora(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let shore = 0.52;
    let water = y > shore;
    let (u, v) = if water { (x + (noise(x * 4.0, y * 34.0 - t * 1.4) - 0.5) * 0.09 * (y - shore + 0.12) * 5.0, shore - (y - shore) * 1.55) } else { (x, y) };
    let mut o: P = [0.0; 4];
    let up = 1.0 - (v + 1.0) * 0.5;
    lit(&mut o, z.pal(0.06), 0.10 + (1.0 - up) * 0.12 + s.level * 0.05);
    let mut veil = 0.0;
    for k in 0..4 {
        let f = k as f32;
        // нижний край занавеса — волнистая лента
        let fold = (noise(u * (0.85 + f * 0.22) + t * (0.055 + f * 0.018) + f * 11.0, t * 0.05 + f) - 0.5) * 0.95 + sin(u * (2.1 + f) + t * 0.32 + f * 2.0) * 0.07;
        let low = 0.10 - f * 0.17 + fold * 0.62;
        let h = low - v;
        if h < -0.10 { continue; }
        let e = z.band(((u / z.asp).abs() * 0.55 + f * 0.13).min(0.92));
        let rays = noise(u * 13.0 + fold * 9.0 + t * 0.35, f * 5.0) * 0.55 + noise(u * 41.0 + fold * 20.0 - t * 0.55, f * 9.0) * 0.45;
        let tall = 0.22 + e * 0.75 + rays * 0.22;
        let k = step(-0.075, 0.035, h) * fall(h.max(0.0) / tall * 3.0) * (0.10 + e * 0.95 + s.kick * 0.05) * (0.40 + rays * 0.95);
        let c = z.pal((0.30 + (h / tall).clamp(0.0, 1.0) * 0.62 + f * 0.05).min(1.0));
        lit(&mut o, c, k * 0.80);
        veil += k;
    }
    let (gx, gy) = (u * 15.0, v * 15.0);
    let (i, j) = (whole(gx), whole(gy));
    let h = hash(i, j);
    if h > 0.84 && !water {
        let d = len(gx - i as f32 - 0.2 - hash(i, j + 91) * 0.6, gy - j as f32 - 0.2 - hash(i + 57, j) * 0.6);
        lit(&mut o, WHITE, step(0.14, 0.0, d) * (h - 0.84) * 6.0 * (0.45 + 0.55 * sin(t * 2.0 + h * 90.0)) / (1.0 + veil * 3.0));
    }
    // горы и лес
    let hill = shore - 0.05 - noise(u * 1.5 + 30.0, 1.0) * 0.24 - noise(u * 5.0 + 9.0, 2.0) * 0.06;
    let trees = shore - 0.015 - (noise(u * 46.0, 4.0) * 0.6 + 0.4) * 0.075 * (0.4 + noise(u * 3.0 + 70.0, 8.0));
    for (top, k) in [(hill, 0.055f32), (trees, 0.012)] {
        let m = ((v - top) / z.dot * if water { 0.4 } else { 1.0 } + 0.5).clamp(0.0, 1.0);
        if m > 0.0 { over(&mut o, z.pal(0.25).map(|c| c * (k + veil.min(1.0) * k * 0.8)), m); }
    }
    if water {
        for c in &mut o[..3] { *c *= 0.60; }
        let glint = noise(x * 9.0 + t * 0.2, y * 70.0 - t * 2.0).powi(7);
        lit(&mut o, z.pal(0.8), glint * (0.10 + s.level * 0.6));
        lit(&mut o, z.pal(0.6), step(0.018, 0.0, y - shore) * 0.10);
    }
    o[3] = 1.0;
    o
}

/// Лава-лампа: воск подсвечен снизу, капли слипаются.
pub fn lava(z: &Scene, x: f32, y: f32) -> P {
    let s = &z.s;
    let (mut f, mut gx, mut gy, mut tone) = (0.0f32, 0.0f32, 0.0f32, 0.0f32);
    for b in &z.lava {
        let (dx, dy) = (x - b[0], (y - b[1]) * 0.88);
        let q = 1.0 / (dx * dx + dy * dy + 0.002);
        let k = b[2] * b[2] * q;
        f += k;
        gx -= 2.0 * dx * k * q; gy -= 2.0 * dy * k * q;
        tone += k * b[3];
    }
    // лужа воска на дне и наверху
    for (at, dir, w) in [(1.12f32, -1.0f32, 0.075f32), (-1.14, 1.0, 0.040)] {
        let d = ((at - y) * -dir).max(0.02) + 0.03 * sin(x * 3.0 + s.time * 0.6);
        let k = w / (d * d + 0.01) * 0.30;
        f += k;
        gy += dir * -2.0 * k / d.max(0.05);
        tone += k * if dir < 0.0 { 0.0 } else { 1.0 };
    }
    let warm = ((y + 1.0) * 0.5).clamp(0.0, 1.0);
    let mut o: P = [0.0; 4];
    over(&mut o, z.pal(0.05 + warm * 0.12).map(|c| c * (0.07 + warm * warm * 0.26 + s.level * 0.07)), 1.0);
    lit(&mut o, z.pal(0.45), (f * f).min(1.0) * (0.16 + s.bass * 0.30));
    let edge = ((f - 1.0) / (len(gx, gy) * z.dot).max(1e-4) + 0.5).clamp(0.0, 1.0);
    if edge > 0.0 {
        let tall = 1.0 - 1.0 / f.max(1.0);
        let flat = (1.0 - tall).powi(2);
        let g = len(gx, gy).max(1e-5);
        let (nx, ny) = (-gx / g * flat, -gy / g * flat);
        let tone = tone / f.max(1e-6);
        let glow = 0.30 + warm * 0.52 + s.level * 0.32;
        let mut c = z.pal(0.25 + tone * 0.30 + tall * 0.42).map(|v| v * glow * (0.68 + tall * 0.55));
        let hi = z.pal(0.98);
        let rim = flat * flat;
        let spot = (-nx * 0.55 - ny * 0.95).max(0.0).powi(5);
        for i in 0..3 { c[i] += hi[i] * (rim * 0.34 + ny.max(0.0) * 0.36 * warm) + spot * 0.55; }
        over(&mut o, c, edge);
    }
    o
}

/// Калейдоскоп: осколки цветного стекла в двенадцати зеркалах.
pub fn kaleido(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let r = len(x, y);
    let part = TAU / 12.0;
    let mut a = (y.atan2(x) + t * 0.07).rem_euclid(part);
    a = (a - part * 0.5).abs();
    let (mut px, mut py) = (cos(a) * r, sin(a) * r);
    // второе отражение дробит узор
    for k in 0..2 {
        let q = 0.36 + k as f32 * 0.26 + 0.07 * sin(t * 0.23 + k as f32);
        px = (px - q).abs();
        let (c, d) = (cos(0.6 + t * 0.045), sin(0.6 + t * 0.045));
        (px, py) = (px * c - py * d, px * d + py * c);
    }
    let (gx, gy) = (px * 4.4 + sin(t * 0.17) * 1.5 + 20.0, py * 4.4 + cos(t * 0.13) * 1.5 + 20.0);
    let (i, j) = (whole(gx), whole(gy));
    let (mut near, mut next, mut id, mut ex, mut ey) = (9.0f32, 9.0f32, 0.0f32, 0.0f32, 0.0f32);
    for b in -1..=1 { for q in -1..=1 {
        let h = hash(i + q, j + b);
        let (dx, dy) = (q as f32 + 0.15 + 0.7 * h - (gx - i as f32), b as f32 + 0.15 + 0.7 * hash(j + b, i + q) - (gy - j as f32));
        let d = len(dx, dy);
        if d < near { (next, near, id, ex, ey) = (near, d, h, dx, dy); } else if d < next { next = d; }
    } }
    let v = z.band((id * 0.55 + r * 0.35).min(0.92));
    let seam = next - near;
    let glass = step(0.02, 0.09, seam);
    let mut o: P = [0.0; 4];
    let far = step(1.55, 0.75, r);
    lit(&mut o, z.pal(0.05 + id * 0.95), glass * (0.08 + v * 1.05 + s.kick * 0.05) * (1.1 - near * 0.55) * far);
    let facet = ((ex * 0.7 + ey * 0.7) / near.max(0.05) * 0.5 + 0.5).clamp(0.0, 1.0);
    lit(&mut o, z.pal(0.9), glass * step(0.30, 0.06, seam) * facet * (0.10 + v * 0.65) * far);
    lit(&mut o, WHITE, glass * facet.powi(12) * (0.05 + v * 0.38) * far);
    lit(&mut o, z.pal(0.95), fall(r * 11.0) * (0.15 + s.bass * 0.85));
    o
}

/// Крупные мягкие пятна цвета, как подсветка в студии.
pub fn mesh(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let w = noise(x * 1.1 + t * 0.12, y * 1.1 - t * 0.09) - 0.5;
    let (x, y) = (x + w * 0.75, y + (noise(x * 1.3 - t * 0.10, y * 1.3 + 7.0) - 0.5) * 0.75);
    let mut o: P = [0.0; 4];
    for k in 0..6 {
        let f = k as f32;
        let v = z.band(f / 6.0 * 0.85);
        let (cx, cy) = (sin(t * (0.17 + f * 0.023) + f * 1.9) * z.asp * 0.68, cos(t * (0.21 - f * 0.017) + f * 2.7) * 0.62);
        let size = 0.66 + v * 0.60 + s.kick * 0.03;
        let d = len(x - cx, y - cy) / size;
        let c = (1.0 - d * d * 0.42).max(0.0);
        lit(&mut o, z.pal(0.05 + f * 0.18), c * c * (0.16 + v * 0.62));
    }
    // тонкое зерно убирает полосы на плавных переходах
    let grain = hash((x * 900.0) as i32, (y * 900.0) as i32) * 0.012;
    lit(&mut o, WHITE, grain);
    o
}

/// Пламя: языки рвутся вверх и сужаются, у основания белый жар.
pub fn fire(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let up = (1.02 - y) * 0.5;
    let u = (x / z.asp).abs().min(1.0);
    let e = z.band(u * 0.85);
    // чем выше, тем сильнее сносит и тем мельче клочья
    let sway = (noise(x * 1.7 + 5.0, y * 1.1 + t * 1.3) - 0.5) * (0.10 + up * 0.85);
    let (qx, qy) = (x + sway, y * 0.62 + t * (1.35 + s.level * 0.25));
    let big = noise(qx * 2.5, qy * 1.7);
    let mid = noise(qx * 5.6 + big * 1.6, qy * 3.3 + 7.0);
    let fine = noise(qx * 12.0 - big * 2.0, qy * 6.4 + 21.0);
    let n = big * 0.52 + mid * 0.33 + fine * 0.15;
    let tall = 0.13 + e * 0.88 + s.kick * 0.07 * (1.0 - u);
    let heat = (1.10 - up / tall) * 0.62 + (n - 0.5) * 1.55 * (0.35 + (up / tall).min(1.0));
    let heat = heat.max(0.0);
    let mut o: P = [0.0; 4];
    let ground = fall(up * 9.0) * (0.16 + e * 0.75);
    if z.own {
        let v = (heat * 1.25).min(1.35);
        let (dark, red, orange, hot) = ([0.22, 0.012, 0.0], [0.85, 0.10, 0.012], [1.0, 0.46, 0.06], [1.18, 0.98, 0.56]);
        let c = if v < 0.25 { mix(BLACK, dark, v * 4.0) } else if v < 0.5 { mix(dark, red, (v - 0.25) * 4.0) } else if v < 0.8 { mix(red, orange, (v - 0.5) / 0.3) } else { mix(orange, hot, ((v - 0.8) / 0.5).min(1.0)) };
        lit(&mut o, c, 1.0);
        lit(&mut o, [1.0, 0.36, 0.05], ground);
        lit(&mut o, [1.0, 0.22, 0.03], fall(up * 2.4) * (0.03 + s.level * 0.20));
    } else {
        lit(&mut o, z.pal((heat * 0.95).min(1.0)), (heat * 1.5).min(1.2));
        lit(&mut o, WHITE, (heat - 0.85).max(0.0) * 0.55);
        lit(&mut o, z.pal(0.9), ground);
        lit(&mut o, z.pal(0.3), fall(up * 2.4) * (0.03 + s.level * 0.20));
    }
    o
}

/// Ткань под боковым светом: складки идут от ударов, вблизи видно переплетение нитей.
pub fn cloth(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let f = |x: f32, y: f32| {
        let r = len(x, y);
        let v = z.band((r * 0.42).min(0.92));
        let w = noise(x * 0.9 + t * 0.12, y * 0.9 - t * 0.08);
        sin(x * 2.3 + y * 1.1 + w * 4.0 + t * 0.9) * 0.075 + sin(y * 3.1 - x * 1.2 - t * 0.7 + w * 3.0) * 0.050 + sin(r * 8.0 - t * 3.4 + w * 1.5) * v * 0.085 / (1.0 + r * 0.5)
    };
    let h = f(x, y);
    let (gx, gy) = ((f(x + 0.012, y) - h) / 0.012, (f(x, y + 0.012) - h) / 0.012);
    let k = 1.0 / (1.0 + gx * gx + gy * gy).sqrt();
    let day = ((0.50 * gx + 0.72 * gy + 0.62) * k).clamp(0.0, 1.0);
    let sheen = ((0.36 * gx + 0.52 * gy + 0.84) * k * 0.93).clamp(0.0, 1.0).powi(22);
    let edge = 1.0 - k;
    // нити: две волны под прямым углом, сдвинутые складкой
    let (a, b) = ((x + gx * 0.05) * 95.0, (y + gy * 0.05) * 95.0);
    let weave = if z.dot < 0.012 { 1.0 + 0.10 * sin(a) * sin(b) } else { 1.0 };
    let tone = 0.10 + (x / z.asp * 0.25 + 0.25) + (y + 1.0) * 0.14 + h * 1.6;
    let mut o: P = [0.0; 4];
    lit(&mut o, z.pal(tone), (0.05 + day * day * (0.72 + s.level * 0.35)) * weave);
    lit(&mut o, z.pal((tone + 0.35).min(1.0)), sheen * (0.30 + s.level * 0.35) + edge * day * 0.55);
    o[3] = 1.0;
    o
}

/// Дым поднимается из каждой полосы спектра и закручивается.
pub fn smoke(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let up = (1.0 - y) * 0.5; // 0 внизу
    let bend = (cloud(x * 1.5 + 10.0, y * 1.5 + t * 0.55) - 0.5) * up * 1.15;
    let (qx, qy) = (x + bend, y + t * 0.85);
    let w = cloud(qx * 2.4, qy * 1.8);
    let v = cloud(qx * 3.3 + w * 2.3, qy * 2.5 + w * 1.7);
    let u = ((qx / z.asp).abs() * 0.92).min(0.95);
    let e = z.band(u * 0.9);
    let tall = 0.10 + e * 1.05 + s.kick * 0.05;
    let body = step(tall * 1.35, tall * 0.10, up + (0.5 - v) * 0.62);
    let wisp = 1.0 - (v * 2.0 - 1.0).abs();
    let lit_side = (cloud(qx * 3.3 + w * 2.3 - 0.12, qy * 2.5 + w * 1.7 - 0.14) - v) * 3.6;
    let mut o: P = [0.0; 4];
    let c = z.pal(0.10 + (1.0 - (up / tall.max(0.05)).min(1.0)) * 0.55 + v * 0.30);
    lit(&mut o, c, body * (0.10 + wisp * wisp * 0.62 + e * 0.42) * (0.70 + lit_side.clamp(-0.45, 0.9)));
    lit(&mut o, z.pal(0.95), fall(up * 15.0) * (0.10 + e * 0.95));
    lit(&mut o, z.pal(0.8), body * wisp.powi(9) * (0.10 + s.high * 0.8));
    o
}

/// Чёрная дыра: диск, дальняя сторона которого видна над тенью.
pub fn black_hole(z: &Scene, x: f32, y: f32) -> P {
    let (s, t) = (&z.s, z.s.time);
    let (c, n) = (cos(-0.22), sin(-0.22));
    let (x, y) = (x * c - y * n, x * n + y * c);
    let r = len(x, y).max(1e-3);
    let hole = 0.235 + s.bass * 0.012;
    let mut o: P = [0.0; 4];
    let disk = |o: &mut P, px: f32, py: f32, k: f32| {
        // px, py — точка на плоскости диска
        let q = len(px, py);
        if !(0.40..1.75).contains(&q) { return; }
        let a = py.atan2(px);
        let spin = t * 1.5 / (q * q.sqrt()) + s.bass * 0.35;
        let (ca, sa) = (cos(a + spin), sin(a + spin));
        let gas = noise(ca * 3.0 + 9.0, sa * 3.0 + q * 9.0) * 0.45 + noise(ca * 7.0 + 30.0, sa * 7.0 + q * 24.0) * 0.35 + noise(q * 46.0, a * 0.8 + 9.0) * 0.20;
        let v = z.band(((q - 0.40) / 1.35 * 0.85).min(0.92));
        let hot = (1.0 - (q - 0.40) / 1.35).max(0.0);
        // сторона, которая летит на нас, ярче
        let doppler = 1.0 + 0.62 * cos(a + PI);
        let edge = step(0.40, 0.47, q) * step(1.75, 1.05, q);
        let l = edge * (0.18 + hot * hot * 1.05) * (0.25 + gas * 1.15) * (0.42 + v * 1.25 + s.kick * 0.10) * doppler * k;
        lit(o, z.pal(0.15 + hot * 0.72 + gas * 0.15), l);
        lit(o, WHITE, l * hot.powi(3) * 0.38);
    };
    let tilt = 0.20;
    // свет сзади огибает дыру: дуга над тенью и слабая под ней
    if r > hole * 1.02 {
        let q = 0.42 + (r - hole) * 2.6;
        let top = step(0.10, -0.30, y / r) * 0.95 + step(0.0, 0.7, y / r) * 0.34;
        disk(&mut o, x / r * q, y.abs() / r * q, top * step(hole * 2.5, hole * 1.15, r));
        disk(&mut o, x, y / tilt, step(0.0, -0.03, y) * 0.75);
    }
    let shade = ((hole - r) / z.dot + 0.5).clamp(0.0, 1.0);
    if shade > 0.0 { over(&mut o, BLACK, shade); }
    let ring = (r - hole * 1.045).abs();
    lit(&mut o, mix(z.pal(0.95), WHITE, 0.4), fall(ring * 130.0) * (0.55 + s.level * 0.6) + fall(ring * 26.0) * (0.10 + s.bass * 0.20));
    disk(&mut o, x, y / tilt, step(-0.012, 0.015, y));
    lit(&mut o, z.pal(0.35), fall(r * 2.6) * (0.05 + s.bass * 0.16));
    o
}
