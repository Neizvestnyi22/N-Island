//! Холст и перья: сглаженные линии, кривые, круги, скруглённые столбики, многоугольники, объём и ореол.

use super::crew;
use super::quad::{Q, between};
use super::Cue;
use std::collections::VecDeque;
use std::f32::consts::{PI, TAU};

pub type C = [f32; 3];
pub type Hist = VecDeque<[f32; 64]>;
pub const WHITE: C = [1.0; 3];
pub const BLACK: C = [0.0; 3];

#[inline(always)]
pub fn mix(a: C, b: C, k: f32) -> C { std::array::from_fn(|i| a[i] + (b[i] - a[i]) * k) }
#[inline(always)]
pub fn dim(a: C, k: f32) -> C { a.map(|v| v * k) }
#[inline(always)]
pub fn step(a: f32, b: f32, v: f32) -> f32 {
    let t = ((v - a) / (b - a)).clamp(0.0, 1.0);
    t * t * (3.0 - 2.0 * t)
}
#[inline(always)]
pub fn whole(v: f32) -> i32 {
    let i = v as i32;
    i - ((i as f32) > v) as i32
}
#[inline(always)]
pub fn hash(x: i32, y: i32) -> f32 {
    let mut h = (x.wrapping_mul(374_761_393) ^ y.wrapping_mul(668_265_263)) as u32;
    h = (h ^ (h >> 13)).wrapping_mul(1_274_126_177);
    ((h ^ (h >> 16)) & 0xFFFF) as f32 / 65_535.0
}
#[inline(always)]
pub fn noise(x: f32, y: f32) -> f32 {
    let (i, j) = (whole(x), whole(y));
    let f = |v: f32| v * v * (3.0 - 2.0 * v);
    let (u, v) = (f(x - i as f32), f(y - j as f32));
    let top = hash(i, j) + (hash(i + 1, j) - hash(i, j)) * u;
    let low = hash(i, j + 1) + (hash(i + 1, j + 1) - hash(i, j + 1)) * u;
    top + (low - top) * v
}
/// Три слоя шума, 0…1.
#[inline(always)]
pub fn cloud(x: f32, y: f32) -> f32 {
    noise(x, y) * 0.55 + noise(x * 2.03 + 17.0, y * 2.03 - 9.0) * 0.29 + noise(x * 4.1 - 5.0, y * 4.1 + 31.0) * 0.16
}
/// Синус без вызова библиотеки, ошибка меньше 0,0003.
#[inline(always)]
pub fn sin(x: f32) -> f32 {
    let t = x * std::f32::consts::FRAC_1_PI;
    let n = (t + if t < 0.0 { -0.5 } else { 0.5 }) as i32;
    let r = (t - n as f32) * PI;
    let q = r * r;
    let s = r * (1.0 + q * (-0.166_666_55 + q * (0.008_332_2 - q * 0.000_195_2)));
    if n & 1 == 0 { s } else { -s }
}
#[inline(always)]
pub fn cos(x: f32) -> f32 { sin(x + PI * 0.5) }
pub fn hex(v: u32) -> C { [(v >> 16 & 255) as f32 / 255.0, (v >> 8 & 255) as f32 / 255.0, (v & 255) as f32 / 255.0] }

/// Камера для объёмных сцен: поворот, наклон, расстояние.
#[derive(Clone, Copy)]
pub struct Eye { sy: f32, cy: f32, sx: f32, cx: f32, far: f32, size: f32, ox: f32, oy: f32 }

impl Eye {
    /// Точка на экране и близость: 1 — в центре сцены, больше — ближе.
    #[inline(always)]
    pub fn see(&self, p: [f32; 3]) -> (f32, f32, f32) {
        let (x, z) = (p[0] * self.cy + p[2] * self.sy, p[2] * self.cy - p[0] * self.sy);
        let (y, z) = (p[1] * self.cx - z * self.sx, z * self.cx + p[1] * self.sx);
        let k = self.far / (self.far + z).max(0.08);
        (self.ox + x * k * self.size, self.oy + y * k * self.size, k)
    }
    /// Куда смотрит нормаль: 1 — на зрителя.
    #[inline(always)]
    pub fn face(&self, n: [f32; 3]) -> f32 {
        let z = n[2] * self.cy - n[0] * self.sy;
        -(z * self.cx + n[1] * self.sx)
    }
}

#[derive(Default)]
pub struct G {
    pub w: usize,
    pub h: usize,
    pub fw: f32,
    pub fh: f32,
    pub cx: f32,
    pub cy: f32,
    /// Короткая сторона и единица размера: толщина тонкой линии.
    pub m: f32,
    pub u: f32,
    pub px: Vec<[f32; 4]>,
    old: Vec<[f32; 4]>,
    soft: Vec<[f32; 4]>,
    soft2: Vec<[f32; 4]>,
    /// Есть ли что-нибудь в большой точке: пустые места финал пропускает.
    full: Vec<bool>,
    mask: Vec<f32>,
    tone: Vec<f32>,
    hit: Vec<u32>,
    lut: Vec<C>,
    pub bands: Vec<f32>,
    pub peaks: Vec<f32>,
    pub wave: Vec<f32>,
    pub gain: f32,
    pub level: f32,
    pub bass: f32,
    pub mid: f32,
    pub high: f32,
    /// 1 сразу после удара, гаснет за треть секунды.
    pub kick: f32,
    pub beat: bool,
    pub own: bool,
    pub t: f32,
    pub dt: f32,
    pub dens: f32,
    pub punch: f32,
    trail: f32,
    pub seed: u32,
}

impl G {
    pub fn size(&mut self, w: usize, h: usize) {
        (self.w, self.h, self.fw, self.fh) = (w, h, w as f32, h as f32);
        (self.cx, self.cy, self.m) = (self.fw * 0.5, self.fh * 0.5, w.min(h) as f32);
        self.u = (self.m / 220.0).max(0.55);
        self.px = vec![[0.0; 4]; w * h];
        self.mask = vec![0.0; w * h];
        self.tone = vec![0.0; w * h];
        self.old = Vec::new();
        self.gain = 2.0;
    }

    pub fn listen(&mut self, c: &Cue, bands: &[f32], peaks: &[f32], wave: &[f32], lut: &[u32]) {
        for (to, from) in [(&mut self.bands, bands), (&mut self.peaks, peaks), (&mut self.wave, wave)] {
            to.clear();
            to.extend(from.iter().map(|v| if v.is_finite() { v.clamp(-1.0, 1.0) } else { 0.0 }));
        }
        self.lut.clear();
        self.lut.extend(lut.iter().map(|&v| hex(v)));
        (self.t, self.dt, self.level) = (c.time, c.dt.clamp(0.001, 0.2), c.level.clamp(0.0, 1.0));
        (self.dens, self.punch, self.trail) = (c.density.clamp(0.3, 3.0), c.punch.clamp(0.0, 2.0), c.trail.clamp(0, 100) as f32);
        (self.beat, self.own) = (c.beat != 0, c.own != 0);
        self.kick = (1.0 - c.since / 0.32).clamp(0.0, 1.0) * self.punch;
        (self.bass, self.mid, self.high) = (self.group(0.0, 0.12), self.group(0.15, 0.5), self.group(0.55, 1.0));
        // тихие треки тоже дают заметную волну
        let top = self.wave.iter().fold(0.02f32, |m, v| m.max(v.abs()));
        let want = (0.85 / top).clamp(1.0, 12.0);
        self.gain += (want - self.gain) * if want < self.gain { 0.3 } else { 0.04 };
    }

    // ---------------------------------------------------------------- звук и цвет

    #[inline(always)]
    pub fn pal(&self, t: f32) -> C { self.lut[(t.clamp(0.0, 1.0) * 255.0) as usize & 255] }

    #[inline(always)]
    fn at(src: &[f32], u: f32) -> f32 {
        // самые первые полосы (32–40 Гц) почти всегда гудят — начинаем со второй
        let f = 1.0 + u.clamp(0.0, 1.0) * 60.0;
        let i = f as usize;
        let k = f - i as f32;
        src[i] + (src[i + 1] - src[i]) * k * k * (3.0 - 2.0 * k)
    }
    /// Громкость на месте 0…1 вдоль спектра, басы слева.
    #[inline(always)]
    pub fn band(&self, u: f32) -> f32 { Self::at(&self.bands, u) }
    #[inline(always)]
    pub fn peak(&self, u: f32) -> f32 { Self::at(&self.peaks, u) }
    pub fn was(row: &[f32; 64], u: f32) -> f32 { Self::at(row, u) }
    pub fn group(&self, a: f32, b: f32) -> f32 {
        let n = ((b - a) * 40.0).ceil().max(1.0);
        (0..n as i32).map(|i| self.band(a + (b - a) * (i as f32 + 0.5) / n)).sum::<f32>() / n
    }
    /// Форма звука на месте 0…1, с автоусилением.
    #[inline(always)]
    pub fn wav(&self, u: f32) -> f32 {
        let f = u.clamp(0.0, 1.0) * (self.wave.len() - 1) as f32;
        let i = f as usize;
        let (a, b) = (self.wave[i], self.wave[(i + 1).min(self.wave.len() - 1)]);
        (a + (b - a) * (f - i as f32)) * self.gain
    }
    pub fn now(&self) -> [f32; 64] { std::array::from_fn(|i| self.bands[i]) }
    pub fn rnd(&mut self) -> f32 {
        self.seed ^= self.seed << 13;
        self.seed ^= self.seed >> 17;
        self.seed ^= self.seed << 5;
        (self.seed >> 8) as f32 / 16_777_216.0
    }
    /// Случайное от −1 до 1.
    pub fn any(&mut self) -> f32 { self.rnd() * 2.0 - 1.0 }
    /// Сколько штук рисовать с учётом настройки «плотность».
    pub fn many(&self, n: f32, lo: usize, hi: usize) -> usize { ((n * self.dens) as usize).clamp(lo, hi) }

    // ---------------------------------------------------------------- кадр целиком

    /// Сколько прошлого кадра оставить: `keep` — доля за 1/60 секунды при следе 50.
    fn keep(&self, keep: f32) -> f32 {
        let t = self.trail;
        let k = if keep <= 0.0 { ((t - 50.0) / 50.0).max(0.0) * 0.8 }
            else if t < 50.0 { keep * (0.35 + 0.65 * t / 50.0) }
            else { keep + (0.985 - keep).max(0.0) * (t - 50.0) / 50.0 * 0.85 };
        if k <= 0.0 { 0.0 } else { k.powf((self.dt * 60.0).clamp(0.25, 4.0)) }
    }

    pub fn fade(&mut self, keep: f32) {
        let k = self.keep(keep);
        let (k, low, dark) = (Q::all(k), Q::all(0.002), k <= 0.001);
        crew::rows(&mut self.px, self.w, |_, row| {
            if dark { row.fill([0.0; 4]) } else { for p in row { (Q::of(p) * k).drop_below(low).put(p); } }
        });
    }

    /// Все точки картинки, строками на нескольких ядрах: `line(полотно, строка, её точки)`.
    pub fn rows(&mut self, line: impl Fn(&G, usize, &mut [[f32; 4]]) + Sync) {
        let mut px = std::mem::take(&mut self.px);
        let g = &*self;
        crew::rows(&mut px, g.w, |y, row| line(g, y, row));
        self.px = px;
    }

    /// «Эхо»: прошлый кадр чуть увеличен, повёрнут и притушен — отсюда спирали и тоннели.
    pub fn echo(&mut self, zoom: f32, rot: f32, keep: f32) {
        let k = self.keep(keep);
        if self.old.len() != self.px.len() { self.old = vec![[0.0; 4]; self.px.len()]; }
        std::mem::swap(&mut self.px, &mut self.old);
        let (c, s) = (rot.cos() / zoom, -rot.sin() / zoom);
        let (w, h, ox, oy) = (self.w, self.h, self.cx, self.cy);
        let old = &self.old;
        let (k, low) = (Q::all(k), Q::all(0.002));
        crew::rows(&mut self.px, w, |y, row| {
            let dy = y as f32 + 0.5 - oy;
            for (x, out) in row.iter_mut().enumerate() {
                let dx = x as f32 + 0.5 - ox;
                let (sx, sy) = (ox + dx * c - dy * s - 0.5, oy + dx * s + dy * c - 0.5);
                if sx < 0.0 || sy < 0.0 { *out = [0.0; 4]; continue; }
                let (i, j) = (sx as usize, sy as usize);
                if i + 1 >= w || j + 1 >= h { *out = [0.0; 4]; continue; }
                let (u, v) = (Q::all(sx - i as f32), Q::all(sy - j as f32));
                let q = j * w + i;
                let (up, down) = (&old[q..q + 2], &old[q + w..q + w + 2]);
                let r = between(between(Q::of(&up[0]), Q::of(&up[1]), u), between(Q::of(&down[0]), Q::of(&down[1]), u), v);
                (r * k).drop_below(low).put(out);
            }
        });
    }

    /// Залить строку плотным цветом.
    pub fn wash(&mut self, y: usize, c: C) { self.px[y * self.w..][..self.w].fill([c[0], c[1], c[2], 1.0]); }

    /// Свет в точке.
    #[inline(always)]
    pub fn lit(&mut self, i: usize, c: C, a: f32) {
        let p = &mut self.px[i];
        p[0] += c[0] * a; p[1] += c[1] * a; p[2] += c[2] * a;
    }
    /// Плотный цвет поверх.
    #[inline(always)]
    pub fn put(&mut self, i: usize, c: C, a: f32) {
        let p = &mut self.px[i];
        let q = 1.0 - a;
        p[0] = p[0] * q + c[0] * a; p[1] = p[1] * q + c[1] * a; p[2] = p[2] * q + c[2] * a; p[3] = p[3] * q + a;
    }

    /// Строки и столбцы картинки, которые задевает прямоугольник.
    #[inline(always)]
    fn clip(&self, x0: f32, y0: f32, x1: f32, y1: f32) -> (usize, usize, usize, usize) {
        ((x0.max(0.0) as usize).min(self.w), (y0.max(0.0) as usize).min(self.h),
         ((x1.max(0.0) + 1.0) as usize).min(self.w), ((y1.max(0.0) + 1.0) as usize).min(self.h))
    }

    // ---------------------------------------------------------------- перья

    /// Полоска с круглыми концами: `r` — половина толщины, цвет переходит от `c0` к `c1`.
    #[inline(always)]
    fn seg(&self, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, mut dot: impl FnMut(usize, f32, f32)) {
        if !(x0 + y0 + x1 + y1 + r).is_finite() { return; }
        let (dx, dy) = (x1 - x0, y1 - y0);
        let l2 = dx * dx + dy * dy;
        let k = r + 0.75;
        let (ax, bx) = (x0.min(x1) - k, x0.max(x1) + k);
        let (_, ya, _, yb) = self.clip(0.0, y0.min(y1) - k, 0.0, y0.max(y1) + k);
        if bx < 0.0 || ax > self.fw { return; }
        let steep = dy.abs() > 1e-3;
        let half = if steep { k * l2.sqrt() / dy.abs() } else { 0.0 };
        let inv = if l2 > 1e-6 { 1.0 / l2 } else { 0.0 };
        for y in ya..yb {
            let py = y as f32 + 0.5 - y0;
            let (mut a, mut b) = (ax, bx);
            if steep {
                let c = x0 + py * dx / dy;
                a = a.max(c - half);
                b = b.min(c + half);
            }
            if b < 0.0 || a > b { continue; }
            let row = y * self.w;
            let (from, to) = ((a.max(0.0) as usize).min(self.w), ((b + 1.0) as usize).min(self.w));
            let (sx, sy, qi, py4) = (Q::all(dx), Q::all(dy), Q::all(inv), Q::all(py));
            let base = Q::all(py * dy);
            let mut x = from;
            while x < to {
                let p0 = x as f32 + 0.5 - x0;
                let px = Q::of(&[p0, p0 + 1.0, p0 + 2.0, p0 + 3.0]);
                let t = ((px * sx + base) * qi).max(Q::all(0.0)).min(Q::all(1.0));
                let (ex, ey) = (px - sx * t, py4 - sy * t);
                let cover = Q::all(r + 0.5) - (ex * ex + ey * ey).sqrt();
                if cover.any() {
                    let (mut v, mut u) = ([0.0; 4], [0.0; 4]);
                    cover.put(&mut v);
                    t.put(&mut u);
                    for i in 0..(to - x).min(4) { if v[i] > 0.0 { dot(row + x + i, v[i], u[i]); } }
                }
                x += 4;
            }
        }
    }

    pub fn line2(&mut self, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, c0: C, c1: C, a: f32) {
        if a <= 0.003 { return; }
        // тоньше точки — та же ширина, но бледнее
        let (r, a) = if r < 0.5 { (0.5, a * r * 2.0) } else { (r, a) };
        let mut px = std::mem::take(&mut self.px);
        self.seg(x0, y0, x1, y1, r, |i, v, t| {
            let (c, k) = (mix(c0, c1, t), v.min(1.0) * a);
            let p = &mut px[i];
            p[0] += c[0] * k; p[1] += c[1] * k; p[2] += c[2] * k;
        });
        self.px = px;
    }
    pub fn line(&mut self, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, c: C, a: f32) { self.line2(x0, y0, x1, y1, r, c, c, a) }
    /// Непрозрачная полоска.
    pub fn stick(&mut self, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, c: C, a: f32) {
        let mut px = std::mem::take(&mut self.px);
        self.seg(x0, y0, x1, y1, r.max(0.5), |i, v, _| {
            let (p, k) = (&mut px[i], v.min(1.0) * a);
            for n in 0..3 { p[n] = p[n] * (1.0 - k) + c[n] * k; }
            p[3] = p[3] * (1.0 - k) + k;
        });
        self.px = px;
    }
    /// Хвост: от яркой головы к нулю.
    pub fn tail(&mut self, x: f32, y: f32, tx: f32, ty: f32, r: f32, c: C, a: f32) { self.line2(x, y, tx, ty, r, dim(c, a), BLACK, 1.0) }

    /// Ломаная без ярких узлов на стыках. `ink(доля пути)` — цвет, уже умноженный на яркость.
    pub fn trace(&mut self, pts: &[(f32, f32)], closed: bool, r: f32, ink: impl Fn(f32) -> C) {
        let (r, thin) = if r < 0.5 { (0.5, r * 2.0) } else { (r, 1.0) };
        self.path(pts, closed, r, |t, v| dim(ink(t), v.min(1.0) * thin));
    }
    /// То же с мягким светом вокруг: ореол, цвет, белая сердцевина — за один проход.
    pub fn neon(&mut self, pts: &[(f32, f32)], closed: bool, r: f32, a: f32, ink: impl Fn(f32) -> C) {
        let part = |r: f32| if r < 0.5 { (0.5, r * 2.0) } else { (r, 1.0) };
        let ((far, k0), (mid, k1), (near, k2)) = (part(r * 3.4), part(r * 1.8), part(r));
        self.path(pts, closed, far, |t, v| {
            let c = ink(t);
            let core = (v - far + near).clamp(0.0, 1.0) * k2 * a;
            let k = v.min(1.0) * k0 * a * 0.10 + (v - far + mid).clamp(0.0, 1.0) * k1 * a * 0.24 + core * 0.72;
            [c[0] * k + core * 0.28, c[1] * k + core * 0.28, c[2] * k + core * 0.28]
        });
    }
    /// Точки ломаной по одному разу: `ink(доля пути, насколько точка глубже края)`.
    fn path(&mut self, pts: &[(f32, f32)], closed: bool, r: f32, ink: impl Fn(f32, f32) -> C) {
        let n = if closed { pts.len() } else { pts.len().saturating_sub(1) };
        if n == 0 { return; }
        let (mut mask, mut tone, mut hit) = (std::mem::take(&mut self.mask), std::mem::take(&mut self.tone), std::mem::take(&mut self.hit));
        hit.clear();
        let step = 1.0 / n as f32;
        for i in 0..n {
            let (a, b) = (pts[i], pts[(i + 1) % pts.len()]);
            self.seg(a.0, a.1, b.0, b.1, r, |q, v, t| {
                if v > mask[q] {
                    if mask[q] == 0.0 { hit.push(q as u32); }
                    mask[q] = v;
                    tone[q] = (i as f32 + t) * step;
                }
            });
        }
        for &q in &hit {
            let q = q as usize;
            self.lit(q, ink(tone[q], mask[q]), 1.0);
            mask[q] = 0.0;
        }
        (self.mask, self.tone, self.hit) = (mask, tone, hit);
    }

    /// Круг с ровным краем.
    pub fn disc(&mut self, x: f32, y: f32, r: f32, c: C, a: f32) { self.round(x, y, r, a, |_| c, false) }
    pub fn plate(&mut self, x: f32, y: f32, r: f32, c: C, a: f32) { self.round(x, y, r, a, |_| c, true) }
    /// Круг, цвет которого зависит от расстояния до центра 0…1.
    pub fn round(&mut self, x: f32, y: f32, r: f32, a: f32, ink: impl Fn(f32) -> C, solid: bool) {
        if a <= 0.003 || !(x + y + r).is_finite() || r <= 0.0 { return; }
        let (r, a) = if r < 0.6 { (0.6, a * (r / 0.6) * (r / 0.6)) } else { (r, a) };
        let (x0, y0, x1, y1) = self.clip(x - r - 1.0, y - r - 1.0, x + r + 1.0, y + r + 1.0);
        for j in y0..y1 {
            let dy = j as f32 + 0.5 - y;
            let half = ((r + 0.5) * (r + 0.5) - dy * dy).max(0.0).sqrt();
            for i in ((x - half).max(0.0) as usize).max(x0)..((x + half).max(0.0) as usize + 1).min(x1) {
                let dx = i as f32 + 0.5 - x;
                let d = (dx * dx + dy * dy).sqrt();
                let v = r + 0.5 - d;
                if v <= 0.0 { continue; }
                let (q, k) = (j * self.w + i, v.min(1.0) * a);
                let c = ink((d / r).min(1.0));
                if solid { self.put(q, c, k.min(1.0)) } else { self.lit(q, c, k) }
            }
        }
    }
    /// Мягкое пятно света.
    pub fn glow(&mut self, x: f32, y: f32, r: f32, c: C, a: f32) {
        if a <= 0.003 || !(x + y + r).is_finite() || r <= 0.0 { return; }
        let r = r.max(1.0);
        let (x0, y0, x1, y1) = self.clip(x - r, y - r, x + r, y + r);
        let inv = 1.0 / (r * r);
        let c = Q::of(&[c[0] * a, c[1] * a, c[2] * a, 0.0]);
        for j in y0..y1 {
            let dy = j as f32 + 0.5 - y;
            // только хорда круга, без углов квадрата
            let half = r * r - dy * dy;
            if half <= 0.0 { continue; }
            let half = half.sqrt();
            let (from, to) = (((x - half).max(0.0) as usize).max(x0), ((x + half).max(0.0) as usize + 1).min(x1));
            if from >= to { continue; }
            let flat = 1.0 - dy * dy * inv;
            for (i, p) in self.px[j * self.w + from..j * self.w + to].iter_mut().enumerate() {
                let dx = (from + i) as f32 + 0.5 - x;
                let q = (flat - dx * dx * inv).max(0.0);
                (Q::of(p) + c * Q::all(q * q * q)).put(p);
            }
        }
    }
    /// Светящаяся точка: яркая сердцевина и сияние.
    pub fn star(&mut self, x: f32, y: f32, r: f32, c: C, a: f32) {
        self.glow(x, y, r * 3.6, c, a * 0.45);
        self.disc(x, y, r, mix(c, WHITE, 0.45), a);
    }
    pub fn ring(&mut self, x: f32, y: f32, r: f32, wide: f32, c: C, a: f32) {
        if a <= 0.003 || r <= 0.0 || !(x + y + r).is_finite() { return; }
        let (wide, a) = if wide < 0.5 { (0.5, a * wide * 2.0) } else { (wide, a) };
        let (out, inn) = (r + wide + 0.5, (r - wide - 0.5).max(0.0));
        let (_, y0, _, y1) = self.clip(0.0, y - out, 0.0, y + out);
        for j in y0..y1 {
            let dy = j as f32 + 0.5 - y;
            let o = out * out - dy * dy;
            if o <= 0.0 { continue; }
            let (o, i) = (o.sqrt(), (inn * inn - dy * dy).max(0.0).sqrt());
            for (a0, a1) in [(x - o, x - i), (x + i, x + o)] {
                let (a0, a1) = if i == 0.0 { if a0 < x { (x - o, x + o) } else { continue } } else { (a0, a1) };
                for q in (a0.max(0.0) as usize).min(self.w)..((a1.max(0.0) + 1.0) as usize).min(self.w) {
                    let dx = q as f32 + 0.5 - x;
                    let v = wide + 0.5 - ((dx * dx + dy * dy).sqrt() - r).abs();
                    if v > 0.0 { self.lit(j * self.w + q, c, v.min(1.0) * a); }
                }
            }
        }
    }

    /// Скруглённый прямоугольник. `ink(по ширине −1…1, по высоте 0 внизу … 1 вверху)`.
    pub fn slab(&mut self, x0: f32, y0: f32, x1: f32, y1: f32, r: f32, a: f32, solid: bool, ink: impl Fn(f32, f32) -> C) {
        let (hw, hh) = ((x1 - x0) * 0.5, (y1 - y0) * 0.5);
        if a <= 0.003 || hw <= 0.0 || hh <= 0.0 || !(x0 + y0 + x1 + y1).is_finite() { return; }
        let r = r.min(hw).min(hh).max(0.0);
        let (mx, my) = (x0 + hw, y0 + hh);
        let (i0, j0, i1, j1) = self.clip(x0 - 1.0, y0 - 1.0, x1 + 1.0, y1 + 1.0);
        for j in j0..j1 {
            let py = j as f32 + 0.5 - my;
            let qy = py.abs() - hh + r;
            for i in i0..i1 {
                let px = i as f32 + 0.5 - mx;
                let qx = px.abs() - hw + r;
                let d = if qx > 0.0 && qy > 0.0 { (qx * qx + qy * qy).sqrt() - r } else { qx.max(qy) - r };
                let v = 0.5 - d;
                if v <= 0.0 { continue; }
                let (q, k) = (j * self.w + i, v.min(1.0) * a);
                let c = ink((px / hw).clamp(-1.0, 1.0), (0.5 - py / (hh * 2.0)).clamp(0.0, 1.0));
                if solid { self.put(q, c, k.min(1.0)) } else { self.lit(q, c, k) }
            }
        }
    }

    /// Закрасить многоугольник (по часовой или против — всё равно). Края сглажены.
    pub fn poly(&mut self, pts: &[(f32, f32)], a: f32, solid: bool, ink: impl Fn(f32, f32) -> C) {
        if pts.len() < 3 || a <= 0.003 || pts.iter().any(|p| !(p.0 + p.1).is_finite()) { return; }
        let lim = |f: fn(f32, f32) -> f32, s: f32, k: usize| pts.iter().fold(s, |m, p| f(m, if k == 0 { p.0 } else { p.1 }));
        let (x0, y0, x1, y1) = self.clip(lim(f32::min, 1e9, 0), lim(f32::min, 1e9, 1), lim(f32::max, -1e9, 0), lim(f32::max, -1e9, 1));
        if x0 >= x1 { return; }
        const SUB: usize = 4;
        let mut cover = vec![0.0f32; x1 - x0 + 1];
        let mut cuts: Vec<f32> = Vec::with_capacity(8);
        for y in y0..y1 {
            cover.fill(0.0);
            for s in 0..SUB {
                let sy = y as f32 + (s as f32 + 0.5) / SUB as f32;
                cuts.clear();
                for i in 0..pts.len() {
                    let (p, q) = (pts[i], pts[(i + 1) % pts.len()]);
                    if (p.1 <= sy) != (q.1 <= sy) { cuts.push(p.0 + (sy - p.1) * (q.0 - p.0) / (q.1 - p.1)); }
                }
                cuts.sort_by(f32::total_cmp);
                for pair in cuts.chunks_exact(2) {
                    let (l, r) = ((pair[0] - x0 as f32).max(0.0), (pair[1] - x0 as f32).min((x1 - x0) as f32));
                    if r <= l { continue; }
                    let (i, j) = (l as usize, r as usize);
                    if i == j { cover[i] += r - l; continue; }
                    cover[i] += 1.0 - (l - i as f32);
                    for v in &mut cover[i + 1..j] { *v += 1.0; }
                    cover[j] += r - j as f32;
                }
            }
            for x in x0..x1 {
                let v = cover[x - x0] / SUB as f32;
                if v <= 0.0 { continue; }
                let c = ink(x as f32 + 0.5, y as f32 + 0.5);
                if solid { self.put(y * self.w + x, c, (v * a).min(1.0)) } else { self.lit(y * self.w + x, c, v * a) }
            }
        }
    }

    /// Закрасить между кривой и строкой `to` (ниже кривой). `ink(x, глубина под кривой в точках)`.
    pub fn under(&mut self, top: &[f32], to: f32, solid: bool, ink: impl Fn(usize, f32) -> (C, f32)) {
        for (x, &y) in top.iter().enumerate().take(self.w) {
            if !y.is_finite() { continue; }
            let y0 = y.max(0.0);
            for j in y0 as usize..(to.clamp(0.0, self.fh) as usize) {
                let v = (j as f32 + 1.0 - y).clamp(0.0, 1.0);
                let (c, a) = ink(x, j as f32 + 0.5 - y);
                if solid { self.put(j * self.w + x, c, (v * a).min(1.0)) } else { self.lit(j * self.w + x, c, v * a) }
            }
        }
    }

    pub fn eye(&self, turn: f32, tilt: f32, far: f32, size: f32) -> Eye {
        Eye { sy: turn.sin(), cy: turn.cos(), sx: tilt.sin(), cx: tilt.cos(), far, size: size * self.m, ox: self.cx, oy: self.cy }
    }
    pub fn eye_at(&self, turn: f32, tilt: f32, far: f32, size: f32, y: f32) -> Eye { Eye { oy: self.fh * y, ..self.eye(turn, tilt, far, size) } }

    /// Точки по кругу: радиус — функция доли оборота.
    pub fn loop_of(&self, n: usize, turn: f32, r: impl Fn(f32) -> f32) -> Vec<(f32, f32)> {
        (0..n).map(|i| {
            let f = i as f32 / n as f32;
            let (a, r) = (f * TAU + turn, r(f));
            (self.cx + cos(a) * r, self.cy + sin(a) * r)
        }).collect()
    }

    // ---------------------------------------------------------------- в 8 бит

    pub fn finish(&mut self, out: &mut [u32], glow: f32) {
        let (w, h) = (self.w, self.h);
        let z: usize = (w.min(h) / 75).clamp(4, 8); // сияние считается на картинке в z раз меньше
        let (gw, gh) = (w.div_ceil(z), h.div_ceil(z));
        let px = &self.px;
        let shine = glow > 0.02;
        if shine {
            self.soft.resize(gw * gh, [0.0; 4]);
            self.soft2.resize(gw * gh, [0.0; 4]);
            self.full.resize(gw * gh, true);
            crew::each(if w * h < 24_000 { 1 } else { crew::hands() }, {
                let (parts, to) = (if w * h < 24_000 { 1 } else { crew::hands() }, crew::Shared::new(&mut self.soft));
                let full = crew::Shared::new(&mut self.full);
                move |p| for j in gh * p / parts..gh * (p + 1) / parts {
                    // SAFETY: строка `j` достаётся только одной части
                    let (line, full) = unsafe { (to.part(j * gw, gw), full.part(j * gw, gw)) };
                    let from = &px[j * z * w..((j + 1) * z).min(h) * w];
                    for (i, c) in line.iter_mut().enumerate() {
                        let (x0, x1) = (i * z, ((i + 1) * z).min(w));
                        let mut sum = Q::all(0.0);
                        for row in from.chunks_exact(w) { for p in &row[x0..x1] { sum = sum + Q::of(p); } }
                        // в сиянии участвует прежде всего яркое, иначе плотные картинки мутнеют
                        let mut v = [0.0; 4];
                        (sum * Q::all(1.0 / (z * z) as f32)).put(&mut v);
                        full[i] = v[0] + v[1] + v[2] + v[3] > 0.0002;
                        let k = step(0.02, 0.85, v[0].max(v[1]).max(v[2])) * 0.8 + 0.2;
                        *c = [v[0] * k, v[1] * k, v[2] * k, 0.0];
                    }
                }
            });
            let r = ((gw.min(gh) as f32 * 0.045) as usize).clamp(1, 24);
            for _ in 0..2 {
                blur(&self.soft, &mut self.soft2, gw, gh, r, true);
                blur(&self.soft2, &mut self.soft, gw, gh, r, false);
            }
        }
        let (soft, full, k) = (&self.soft, &self.full, Q::all(glow * 1.15));
        let (mid, inv) = ((z - 1) as f32 * 0.5, 1.0 / z as f32);
        crew::rows(out, w, |y, to| {
            let row = &px[y * w..][..w];
            let f = ((y as f32 + 0.5) / z as f32 - 0.5).clamp(0.0, (gh - 1) as f32);
            let (j, v) = (f as usize, Q::all(f - f.trunc()));
            let (a, b) = (j * gw, (j + 1).min(gh - 1) * gw);
            // строка сияния: между двумя соседними, дальше — только по горизонтали
            let at = |i: usize| between(Q::of(&soft[a + i]), Q::of(&soft[b + i]), v) * k;
            let (mut left, mut right, mut cell) = (Q::all(0.0), Q::all(0.0), usize::MAX);
            let full = if shine { &full[(y / z) * gw..] } else { &[] };
            let mut x = 0;
            while x < w {
                let mut c = Q::all(0.0);
                if shine {
                    let f = ((x as f32 - mid) * inv).max(0.0); // mid — середина первой большой точки
                    let i = f as usize;
                    if i != cell {
                        cell = i;
                        (left, right) = (at(i.min(gw - 1)), at((i + 1).min(gw - 1)));
                    }
                    if x % z == 0 && !full[x / z] {
                        // большая точка пуста; если и сияния рядом нет — целиком чёрная
                        let mut far = [0.0; 4];
                        left.max(right).max(at((i + 2).min(gw - 1))).put(&mut far);
                        if far[0].max(far[1]).max(far[2]) < 0.002 {
                            let to_x = (x + z).min(w);
                            to[x..to_x].fill(0);
                            x = to_x;
                            continue;
                        }
                    }
                    c = between(left, right, Q::all(f - i as f32));
                }
                let (p, o) = (&row[x], &mut to[x]);
                x += 1;
                c = c + Q::of(p);
                let mut v = [0.0; 4];
                c.put(&mut v);
                let top = v[0].max(v[1]).max(v[2]);
                if top < 0.003 && v[3] < 0.003 { *o = 0; continue; }
                let mut t = top;
                if top > 0.8 {
                    // пересвет плавно упирается в белый
                    let over = top - 0.8;
                    t = 0.8 + 0.2 * over / (over + 0.2);
                    let (s, white) = (t / top, (over / (over + 1.3)).min(0.85) * 0.75);
                    c = between(c * Q::all(s), Q::all(t), Q::all(white));
                }
                let a = v[3].max(t).clamp(0.0, 1.0);
                *o = (c.max(Q::all(0.0)).min(Q::all(a)).pixel() & 0xFF_FFFF) | ((a * 255.0 + 0.5) as u32) << 24;
            }
        });
    }
}

/// Размытие бегущей суммой: время не зависит от радиуса.
fn blur(src: &[[f32; 4]], dst: &mut [[f32; 4]], w: usize, h: usize, r: usize, across: bool) {
    let k = Q::all(1.0 / (2 * r + 1) as f32);
    if across {
        for (from, to) in src.chunks_exact(w).zip(dst.chunks_exact_mut(w)) {
            let mut sum = from[..=r.min(w - 1)].iter().fold(Q::all(0.0), |s, p| s + Q::of(p));
            for i in 0..w {
                (sum * k).put(&mut to[i]);
                if i + r + 1 < w { sum = sum + Q::of(&from[i + r + 1]); }
                if i >= r { sum = sum - Q::of(&from[i - r]); }
            }
        }
        return;
    }
    // вниз — сразу всей строкой: память читается подряд
    let mut sum = vec![[0.0f32; 4]; w];
    let add = |sum: &mut [[f32; 4]], j: usize| for (s, p) in sum.iter_mut().zip(&src[j * w..][..w]) { (Q::of(s) + Q::of(p)).put(s); };
    for j in 0..=r.min(h - 1) { add(&mut sum, j); }
    for j in 0..h {
        for (o, s) in dst[j * w..][..w].iter_mut().zip(&sum) { (Q::of(s) * k).put(o); }
        if j + r + 1 < h { add(&mut sum, j + r + 1); }
        if j >= r { for (s, p) in sum.iter_mut().zip(&src[(j - r) * w..][..w]) { (Q::of(s) - Q::of(p)).put(s); } }
    }
}
