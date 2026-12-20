//! Персонаж в 3D: модель из простых тел (эллипсоиды, конусы, кольца), которые плавно сливаются друг с другом.
//!
//! На каждый пиксель выпускается луч и шагает до поверхности; тела проверяются, только если луч проходит рядом.
//! Лицо — рисунок на поверхности тела: оно поворачивается вместе с головой, а глаза и рот меняются плавно, числами.
//! Свет: тёплый ключевой сверху слева, холодное заполнение, блик «окна», ободок и мягкие тени от шапки и лап.
use std::f32::consts::{PI, TAU};
use std::ops::{Add, AddAssign, Mul, Neg, Sub};

#[derive(Clone, Copy, Default, Debug, PartialEq)]
struct V(f32, f32, f32);
impl Add for V { type Output = V; fn add(self, o: V) -> V { V(self.0 + o.0, self.1 + o.1, self.2 + o.2) } }
impl Sub for V { type Output = V; fn sub(self, o: V) -> V { V(self.0 - o.0, self.1 - o.1, self.2 - o.2) } }
impl Mul<f32> for V { type Output = V; fn mul(self, k: f32) -> V { V(self.0 * k, self.1 * k, self.2 * k) } }
impl Mul for V { type Output = V; fn mul(self, o: V) -> V { V(self.0 * o.0, self.1 * o.1, self.2 * o.2) } }
impl Neg for V { type Output = V; fn neg(self) -> V { V(-self.0, -self.1, -self.2) } }
impl AddAssign for V { fn add_assign(&mut self, o: V) { *self = *self + o } }
impl V {
    fn dot(self, o: V) -> f32 { self.0 * o.0 + self.1 * o.1 + self.2 * o.2 }
    fn len(self) -> f32 { self.dot(self).sqrt() }
    fn norm(self) -> V { let l = self.len(); if l > 1e-9 { self * (1.0 / l) } else { V(0.0, 1.0, 0.0) } }
    fn cross(self, o: V) -> V { V(self.1 * o.2 - self.2 * o.1, self.2 * o.0 - self.0 * o.2, self.0 * o.1 - self.1 * o.0) }
    fn over(self, o: V) -> V { V(self.0 / o.0, self.1 / o.1, self.2 / o.2) }
    fn mix(self, o: V, t: f32) -> V { self * (1.0 - t) + o * t }
}
fn hyp(x: f32, y: f32) -> f32 { (x * x + y * y).sqrt() }
fn step(a: f32, b: f32, x: f32) -> f32 { let t = ((x - a) / (b - a)).clamp(0.0, 1.0); t * t * (3.0 - 2.0 * t) }

/// 0xRRGGBB → линейный свет.
fn lin(c: u32) -> V {
    let f = |s: u32| (((c >> s) & 255) as f32 / 255.0).powf(2.2);
    V(f(16), f(8), f(0))
}

// ---------------------------------------------------------------- что приходит от C#

/// Поза: вся мимика — числами, чтобы одно выражение плавно перетекало в другое. Порядок полей — как в Core/Rust.cs.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Pose {
    /// Пикселей на единицу модели (тело — около 1,7 единицы в ширину) и где на картинке её центр.
    pub scale: f32, pub cx: f32, pub cy: f32, pub time: f32,
    pub skin: i32, pub hat: i32, pub glasses: i32, pub prop: i32,
    pub tint: u32, pub accent: u32,
    pub alpha: f32, pub glow: f32,
    pub yaw: f32, pub pitch: f32, pub roll: f32, pub x: f32, pub y: f32, pub squash: f32,
    pub eye_l: i32, pub eye_r: i32,
    pub open_l: f32, pub open_r: f32, pub eye: f32, pub look_x: f32, pub look_y: f32,
    /// Веко сверху (0 — поднято), его наклон (+ сердито, − грустно) и щека, поджимающая глаз снизу.
    pub lid: f32, pub lid_ang: f32, pub lower: f32,
    pub brow: f32, pub brow_y: f32, pub brow_l: f32, pub brow_r: f32,
    /// Рот: полуширина, улыбка (−1…1), открыт, волна, сдвиг, язык, зубы.
    pub mouth_w: f32, pub mouth_c: f32, pub mouth_o: f32, pub mouth_wave: f32, pub mouth_x: f32, pub tongue: f32, pub teeth: f32,
    pub blush: f32,
    pub lx: f32, pub ly: f32, pub lz: f32, pub rx: f32, pub ry: f32, pub rz: f32,
    pub foot_l: f32, pub foot_r: f32, pub ear_l: f32, pub ear_r: f32, pub tail: f32, pub hat_y: f32,
    pub shadow: f32, pub scarf: f32,
}

/// Летающий значок: вид, цвет, место, размер, поворот, непрозрачность.
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Bit { pub kind: i32, pub color: u32, pub x: f32, pub y: f32, pub z: f32, pub size: f32, pub rot: f32, pub alpha: f32 }

pub const MAX_BITS: usize = 48;

pub mod skin {
    pub const BLOB: i32 = 0;
    pub const CAT: i32 = 1;
    pub const GHOST: i32 = 2;
    pub const ROBOT: i32 = 3;
    pub const BUNNY: i32 = 4;
    pub const PANDA: i32 = 5;
    pub const FOX: i32 = 6;
    pub const DINO: i32 = 7;
    pub const PENGUIN: i32 = 8;
    pub const ALIEN: i32 = 9;
}

// ---------------------------------------------------------------- тела

#[derive(Clone, Copy, PartialEq)]
enum Kind { Ell, Cone, Box, Ring, Cyl, Dome, Ghost }

#[derive(Clone, Copy)]
struct Part {
    kind: Kind,
    /// Насколько мягко сливается с телом; 0 — отдельный предмет.
    blend: f32,
    cast: bool,
    body: bool,
    pos: V, ax: V, ay: V, az: V,
    a: V, round: f32,
    col: V, spec: f32, gloss: f32, emit: f32, metal: f32, stripe: V,
    // границы: центр в модели и его место в мире, радиус, круг на экране
    bc: V, br: f32, sx: f32, sy: f32, sr: f32, wc: V,
}

impl Part {
    fn new(kind: Kind, pos: V, a: V, col: V) -> Part {
        Part { kind, blend: 0.0, cast: false, body: false, pos, ax: V(1.0, 0.0, 0.0), ay: V(0.0, 1.0, 0.0), az: V(0.0, 0.0, 1.0), a, round: 0.0,
            col, spec: 0.35, gloss: 40.0, emit: 0.0, metal: 0.0, stripe: col, bc: pos, br: 0.0, sx: 0.0, sy: 0.0, sr: 0.0, wc: V::default() }
    }
    fn ell(pos: V, r: V, col: V) -> Part { Part::new(Kind::Ell, pos, r, col) }
    fn ball(pos: V, r: f32, col: V) -> Part { Part::new(Kind::Ell, pos, V(r, r, r), col) }
    /// Конус со скруглёнными концами от `p` к `q`.
    fn limb(p: V, q: V, r1: f32, r2: f32, col: V) -> Part {
        let d = q - p;
        Part::new(Kind::Cone, p, V(r1, d.len().max(1e-3), r2), col).along(d)
    }
    /// Дуга кольца в плоскости экрана; `half` — половина угла (π — целое), середина дуги смотрит вверх.
    fn ring(pos: V, big: f32, thin: f32, half: f32, col: V) -> Part { Part::new(Kind::Ring, pos, V(big, thin, half), col) }
    fn cyl(pos: V, r: f32, half: f32, round: f32, col: V) -> Part { Part { round, ..Part::new(Kind::Cyl, pos, V(r, half, 0.0), col) } }
    fn cube(pos: V, half: V, round: f32, col: V) -> Part { Part { round, ..Part::new(Kind::Box, pos, half, col) } }
    fn along(mut self, d: V) -> Part {
        self.ay = d.norm();
        let side = if self.ay.2.abs() > 0.95 { V(1.0, 0.0, 0.0) } else { V(0.0, 0.0, 1.0) };
        self.ax = self.ay.cross(side).norm();
        self.az = self.ax.cross(self.ay);
        self
    }
    /// Повороты вокруг осей x, y, z (по очереди), радианы.
    fn rot(mut self, x: f32, y: f32, z: f32) -> Part {
        for v in [&mut self.ax, &mut self.ay, &mut self.az] { *v = turn(*v, x, y, z); }
        self
    }
    fn soft(mut self, k: f32) -> Part { self.blend = k; self }
    fn shine(mut self, spec: f32, gloss: f32) -> Part { self.spec = spec; self.gloss = gloss; self }
    fn metal(mut self) -> Part { self.metal = 1.0; self.spec = 1.0; self.gloss = 60.0; self }
    fn glow(mut self, e: f32) -> Part { self.emit = e; self }
    fn cast(mut self) -> Part { self.cast = true; self }
    fn stripes(mut self, c: V) -> Part { self.stripe = c; self }

    fn bounds(&mut self) {
        let a = self.a;
        (self.bc, self.br) = match self.kind {
            Kind::Ell | Kind::Dome => (self.pos, a.0.max(a.1).max(a.2)),
            Kind::Cone => (self.pos + self.ay * ((a.1 + a.2 - a.0) * 0.5), ((a.1 + a.0 + a.2) * 0.5).max(a.0).max(a.2)),
            Kind::Box => (self.pos, a.len() + self.round),
            Kind::Ring => (self.pos, a.0 + a.1),
            Kind::Cyl => (self.pos, hyp(a.0, a.1) + self.round),
            Kind::Ghost => (self.pos, 1.12),
        };
    }

    /// Расстояние до поверхности (чуть меньше настоящего — луч не перешагнёт).
    #[inline(always)]
    fn dist(&self, p: V, time: f32) -> f32 {
        let q = p - self.pos;
        let l = V(self.ax.dot(q), self.ay.dot(q), self.az.dot(q));
        let a = self.a;
        match self.kind {
            Kind::Ell => {
                let k0 = l.over(a).len();
                let k1 = l.over(a * a).len();
                if k1 < 1e-6 { -a.0.min(a.1).min(a.2) } else { k0 * (k0 - 1.0) / k1 }
            }
            Kind::Dome => {
                // купол зонта: верх эллипсоида, полый снизу
                let k0 = l.over(a).len();
                let k1 = l.over(a * a).len().max(1e-6);
                let d = k0 * (k0 - 1.0) / k1;
                (d.abs() - 0.02).max(-l.1) * 0.9
            }
            Kind::Cone => {
                let (r1, h, r2) = (a.0, a.1, a.2);
                let b = ((r1 - r2) / h).clamp(-0.999, 0.999);
                let c = (1.0 - b * b).sqrt();
                let x = hyp(l.0, l.2);
                let k = -x * b + l.1 * c;
                if k < 0.0 { hyp(x, l.1) - r1 } else if k > c * h { hyp(x, l.1 - h) - r2 } else { x * c + l.1 * b - r1 }
            }
            Kind::Box => {
                let d = V(l.0.abs() - a.0, l.1.abs() - a.1, l.2.abs() - a.2);
                V(d.0.max(0.0), d.1.max(0.0), d.2.max(0.0)).len() + d.0.max(d.1).max(d.2).min(0.0) - self.round
            }
            Kind::Ring => {
                let (s, c) = a.2.sin_cos();
                let x = l.0.abs();
                let k = if c * x > s * l.1 { x * s + l.1 * c } else { hyp(x, l.1) };
                (l.dot(l) + a.0 * a.0 - 2.0 * a.0 * k).max(0.0).sqrt() - a.1
            }
            Kind::Cyl => {
                let (dx, dy) = (hyp(l.0, l.2) - a.0, l.1.abs() - a.1);
                dx.max(dy).min(0.0) + hyp(dx.max(0.0), dy.max(0.0)) - self.round
            }
            Kind::Ghost => {
                // купол, книзу чуть шире, с волнистым краем
                let y = l.1;
                let wide = 0.78 + 0.08 * step(0.1, -0.8, y);
                let d = if y > 0.06 { V(l.0, (y - 0.06) * 1.06, l.2 * 1.12).len() - wide } else { hyp(l.0, l.2 * 1.12) - wide };
                if d > -0.58 - y { return d * 0.86; } // край далеко
                let ang = l.2.atan2(l.0);
                let cut = -0.78 + 0.075 * (ang * 6.0 + time * 3.2).sin() - y;
                let h = (0.12 - (d - cut).abs()).max(0.0) / 0.12;
                (d.max(cut) + h * h * 0.03) * 0.72
            }
        }
    }
}

fn turn(v: V, x: f32, y: f32, z: f32) -> V {
    let (s, c) = x.sin_cos();
    let v = V(v.0, v.1 * c - v.2 * s, v.1 * s + v.2 * c);
    let (s, c) = y.sin_cos();
    let v = V(v.0 * c + v.2 * s, v.1, -v.0 * s + v.2 * c);
    let (s, c) = z.sin_cos();
    V(v.0 * c - v.1 * s, v.0 * s + v.1 * c, v.2)
}

// ---------------------------------------------------------------- сборка модели

const WHITE: V = V(0.9, 0.9, 0.92);
const DARK: V = V(0.012, 0.012, 0.018);
const BLACK: V = V(0.02, 0.02, 0.026);
const GOLD: V = V(1.0, 0.62, 0.10);
const STEEL: V = V(0.62, 0.64, 0.70);

struct Scene { parts: Vec<Part>, base: V, r: [V; 3], t: V, s: V, smin: f32, px: f32, pose: Pose }

fn build(p: &Pose) -> Scene {
    use skin::*;
    let tint = lin(p.tint);
    let acc = lin(p.accent);
    let sk = p.skin;
    let base = match sk {
        GHOST => tint.mix(WHITE, 0.55),
        PANDA => WHITE.mix(tint, 0.08),
        ROBOT => tint.mix(V(0.75, 0.78, 0.85), 0.35),
        PENGUIN => tint * 0.35 + V(0.01, 0.012, 0.02),
        _ => tint,
    };
    let foot_col = match sk { PANDA => BLACK, ROBOT => V(0.28, 0.3, 0.36), PENGUIN => V(0.95, 0.38, 0.04), _ => base * 0.72 };
    let limb_col = match sk { PANDA => BLACK, ROBOT => V(0.28, 0.3, 0.36), _ => base };
    let mut v: Vec<Part> = Vec::with_capacity(40);
    let body_spec = if sk == ROBOT { 0.9 } else { 0.55 };

    // --- тело и то, что с ним слито
    let torso = match sk {
        ROBOT => Part::cube(V(0.0, 0.0, 0.0), V(0.60, 0.50, 0.42), 0.22, base),
        GHOST => Part::new(Kind::Ghost, V(0.0, 0.0, 0.0), V(1.0, 1.0, 1.0), base),
        _ => Part::ell(V(0.0, 0.0, 0.0), V(0.86, if sk == PENGUIN { 0.84 } else { 0.77 }, 0.74), base),
    };
    v.push(Part { body: true, ..torso.soft(0.12).shine(body_spec, 46.0) });

    for side in [-1.0f32, 1.0] {
        let hand = if side < 0.0 { V(p.lx, p.ly, p.lz) } else { V(p.rx, p.ry, p.rz) };
        let shoulder = V(side * 0.70, -0.10, 0.12);
        if sk == PENGUIN {
            let d = hand - shoulder;
            v.push(Part::ell(shoulder + d * 0.55, V(0.13, 0.30, 0.20), base).along(-d).soft(0.08).shine(0.5, 40.0));
        } else {
            v.push(Part::limb(shoulder, hand, 0.115, 0.145, limb_col).soft(if sk == ROBOT { 0.02 } else { 0.10 }).shine(0.5, 40.0).cast());
        }
        if sk != GHOST {
            let lift = if side < 0.0 { p.foot_l } else { p.foot_r };
            let r = match sk { PENGUIN => V(0.25, 0.09, 0.30), BUNNY => V(0.21, 0.13, 0.34), _ => V(0.21, 0.135, 0.27) };
            let soft = if matches!(sk, PENGUIN | ROBOT | PANDA) { 0.02 } else { 0.09 };
            v.push(Part::ell(V(side * 0.36, -0.73 + lift, 0.20 + lift * 0.3), r, foot_col).soft(soft).shine(0.45, 36.0));
        }
    }
    let ears = [(-1.0f32, p.ear_l), (1.0, p.ear_r)];
    let pink = V(0.95, 0.38, 0.44);
    match sk {
        BLOB if p.hat == 0 => {
            // хвостик капли, покачивается
            let w = (p.time * 2.1).sin() * 0.05 + p.tail * 0.12;
            v.push(Part::limb(V(0.0, 0.60, 0.0), V(w, 1.02, -0.02), 0.26, 0.045, base).soft(0.20).shine(body_spec, 46.0));
        }
        CAT | FOX => {
            let big = if sk == FOX { 1.18 } else { 1.0 };
            for (side, droop) in ears {
                let at = V(side * 0.47, 0.50, 0.02);
                let tip = at + turn(V(0.0, 0.52 * big, 0.0), -droop * 0.5, 0.0, -side * (0.26 + droop * 0.95));
                v.push(Part::limb(at, tip, 0.25 * big, 0.04, if sk == FOX { base.mix(BLACK, 0.1) } else { base }).soft(0.07).shine(0.4, 36.0));
                // розовое внутри уха
                let inner = at + (tip - at) * 0.28 + V(0.0, 0.0, 0.15);
                v.push(Part::limb(inner, inner + (tip - at) * 0.36, 0.13 * big, 0.035, pink.mix(base, 0.25)).soft(0.02).shine(0.15, 20.0));
            }
            // хвост позади, покачивается
            let sway = (p.time * 1.9).sin() * 0.14 + p.tail * 0.3;
            let (a, b, c) = (V(0.42, -0.52, -0.42), V(0.98 + sway * 0.3, -0.36, -0.40), V(1.12 + sway, 0.12, -0.36));
            if sk == FOX {
                v.push(Part::limb(a, b, 0.15, 0.27, base).soft(0.14).shine(0.35, 30.0));
                v.push(Part::limb(b, c, 0.27, 0.17, base).soft(0.14).shine(0.35, 30.0));
                v.push(Part::limb(c, c + (c - b) * 0.42, 0.17, 0.05, WHITE).soft(0.06).shine(0.3, 30.0));
            } else {
                v.push(Part::limb(a, b, 0.11, 0.10, base).soft(0.10).shine(0.45, 36.0));
                v.push(Part::limb(b, c, 0.10, 0.085, base).soft(0.10).shine(0.45, 36.0));
            }
        }
        BUNNY => {
            for (side, droop) in ears {
                let at = V(side * 0.27, 0.58, -0.02);
                let dir = turn(V(0.0, 1.0, 0.0), -droop * 0.25, 0.0, -side * (0.14 + droop * 1.5));
                v.push(Part::ell(at + dir * 0.46, V(0.155, 0.54, 0.10), base).along(dir).soft(0.07).shine(0.4, 36.0));
                v.push(Part::ell(at + dir * 0.48 + V(0.0, 0.0, 0.066), V(0.085, 0.40, 0.055), pink.mix(base, 0.2)).along(dir).soft(0.015).shine(0.15, 20.0));
            }
            v.push(Part::ball(V(0.0, -0.42, -0.74), 0.24, WHITE).soft(0.06));
        }
        PANDA => {
            for (side, droop) in ears {
                v.push(Part::ell(V(side * (0.56 + droop * 0.06), 0.60 - droop * 0.14, -0.04), V(0.24, 0.24, 0.15), BLACK).soft(0.03).shine(0.35, 30.0));
            }
        }
        DINO => {
            for i in 0..4 {
                // гребень от макушки к спине
                let a = -0.10 + i as f32 * 0.46;
                let c = V(0.0, 0.76 * a.cos(), -0.73 * a.sin());
                if i > 0 || p.hat == 0 {
                    v.push(Part::limb(c * 0.93, c * (1.36 - i as f32 * 0.03), 0.15, 0.03, acc).soft(0.03).shine(0.5, 36.0));
                }
            }
            let sway = (p.time * 1.7).sin() * 0.12 + p.tail * 0.3;
            v.push(Part::limb(V(0.3, -0.5, -0.45), V(1.12 + sway, -0.62, -0.5), 0.26, 0.05, base).soft(0.2).shine(0.5, 40.0));
        }
        ALIEN => {
            for side in [-1.0f32, 1.0] {
                let w = (p.time * 2.4 + side).sin() * 0.05;
                let tip = V(side * 0.46 + w, 1.14, 0.06);
                v.push(Part::limb(V(side * 0.26, 0.62, 0.05), tip, 0.06, 0.035, base).soft(0.08));
                v.push(Part::ball(tip + V(0.0, 0.06, 0.0), 0.11, acc).glow(0.9).shine(0.8, 60.0));
            }
        }
        ROBOT => {
            let iron = V(0.5, 0.52, 0.58);
            if p.hat == 0 {
                let w = (p.time * 1.8).sin() * 0.03;
                v.push(Part::limb(V(0.0, 0.66, 0.0), V(w, 0.98, 0.0), 0.045, 0.035, iron).metal());
                v.push(Part::ball(V(w, 1.05, 0.0), 0.10, acc).glow(0.55 + 0.45 * p.glow.min(1.0)).shine(0.8, 60.0));
            }
            for side in [-1.0f32, 1.0] {
                v.push(Part::cyl(V(side * 0.84, 0.10, 0.0), 0.15, 0.04, 0.03, iron).rot(0.0, 0.0, PI / 2.0).metal());
            }
        }
        _ => {}
    }
    // носики и клюв
    let nose = |y: f32, z: f32| V(p.look_x * 0.05, y + p.look_y * 0.03, z);
    match sk {
        CAT => v.push(Part::ell(nose(-0.075, 0.735), V(0.062, 0.044, 0.045), V(0.80, 0.20, 0.26)).shine(0.9, 60.0)),
        BUNNY => v.push(Part::ell(nose(-0.075, 0.735), V(0.055, 0.042, 0.04), V(0.85, 0.25, 0.32)).shine(0.8, 60.0)),
        PANDA | FOX => v.push(Part::ell(nose(-0.085, 0.745), V(0.085, 0.058, 0.055), DARK).shine(1.0, 70.0)),
        PENGUIN => v.push(Part::ell(nose(-0.11, 0.75), V(0.12, 0.06, 0.15), V(0.95, 0.40, 0.04)).shine(0.6, 50.0)),
        _ => {}
    }
    if p.scarf > 0.01 {
        let c = lin(0xD83A3A);
        v.push(Part::ring(V(0.0, -0.44, 0.0), 0.70, 0.115, PI, c).rot(PI / 2.0, 0.0, 0.0).stripes(WHITE).shine(0.1, 12.0));
        v.push(Part::limb(V(0.34, -0.46, 0.64), V(0.42, -0.80, 0.70), 0.10, 0.12, c).stripes(WHITE).shine(0.1, 12.0));
    }
    hat(&mut v, p, acc);
    glasses(&mut v, p);
    prop(&mut v, p, acc);

    // поворот, сжатие (объём сохраняется, низ стоит на месте) и место
    let r = [V(1.0, 0.0, 0.0), V(0.0, 1.0, 0.0), V(0.0, 0.0, 1.0)].map(|a| {
        let (s, c) = p.yaw.sin_cos();
        let a = V(a.0 * c + a.2 * s, a.1, -a.0 * s + a.2 * c);
        let (s, c) = p.pitch.sin_cos();
        let a = V(a.0, a.1 * c - a.2 * s, a.1 * s + a.2 * c);
        let (s, c) = p.roll.sin_cos();
        V(a.0 * c - a.1 * s, a.0 * s + a.1 * c, a.2)
    });
    let sq = p.squash.clamp(0.4, 1.8);
    let s = V(1.0 / sq.sqrt(), sq, 1.0 / sq.sqrt());
    let t = V(p.x, p.y + (sq - 1.0) * 0.78, 0.0);
    let big = s.0.max(s.1);
    for q in &mut v {
        q.bounds();
        let m = q.bc * s;
        q.wc = r[0] * m.0 + r[1] * m.1 + r[2] * m.2 + t;
        let f = CAM / (CAM - q.wc.2);
        (q.sx, q.sy) = (q.wc.0 * f, q.wc.1 * f);
        q.sr = (q.br * big + q.blend * 0.35) * f * 1.04 + 0.01;
    }
    Scene { parts: v, base, r, t, s, smin: s.0.min(s.1), px: 1.0 / p.scale, pose: *p }
}

fn hat(v: &mut Vec<Part>, p: &Pose, acc: V) {
    let y = 0.66 + p.hat_y + match p.skin { skin::ROBOT => 0.05, skin::PENGUIN => 0.08, _ => 0.0 };
    let at = |x: f32, dy: f32, z: f32| V(x, y + dy, z);
    let sway = (p.time * 2.3).sin() * 0.05 - p.roll * 0.35;
    let flat = |q: Part| q.rot(PI / 2.0, 0.0, 0.0);
    match p.hat {
        1 => {
            // кепка: купол, козырёк, пуговка
            let c = lin(0xFF453A);
            v.push(Part::ell(at(0.0, -0.10, -0.02), V(0.60, 0.40, 0.58), c).shine(0.25, 20.0).cast());
            v.push(Part::ell(at(0.0, -0.03, 0.56), V(0.40, 0.055, 0.34), c * 0.75).rot(0.22, 0.0, 0.0).shine(0.25, 20.0).cast());
            v.push(Part::ball(at(0.0, 0.30, -0.02), 0.06, c * 0.7));
        }
        2 => {
            // корона: обруч, зубцы с камнями
            v.push(flat(Part::ring(at(0.0, 0.10, 0.0), 0.40, 0.075, PI, GOLD)).metal().cast());
            for i in 0..6 {
                let a = i as f32 * TAU / 6.0 + PI / 2.0;
                let b = at(a.cos() * 0.40, 0.12, a.sin() * 0.40);
                let t = at(a.cos() * 0.47, 0.42, a.sin() * 0.47);
                v.push(Part::limb(b, t, 0.10, 0.03, GOLD).metal());
                v.push(Part::ball(t + V(0.0, 0.04, 0.0), 0.055, lin([0xFF375F, 0x30D158, 0x0A84FF][i % 3])).shine(1.2, 80.0));
            }
        }
        3 => {
            // бантик
            let c = lin(0xFF5CA8);
            let o = at(0.36, 0.02, 0.26);
            for s in [-1.0f32, 1.0] { v.push(Part::ell(o + V(s * 0.19, 0.03, 0.0), V(0.19, 0.145, 0.09), c).rot(0.0, 0.0, s * 0.35 - 0.3).shine(0.4, 30.0)); }
            v.push(Part::ball(o + V(0.0, 0.01, 0.05), 0.085, c * 0.75).shine(0.4, 30.0));
        }
        4 => {
            // праздничный колпак
            v.push(Part::limb(at(0.0, 0.06, 0.0), at(sway, 0.72, 0.0), 0.33, 0.04, lin(0x5E5CE6)).stripes(lin(0xFFD60A)).shine(0.4, 30.0).cast());
            v.push(Part::ball(at(sway, 0.80, 0.0), 0.105, lin(0xFFD60A)).shine(0.2, 14.0));
        }
        5 => {
            // наушники: дуга над головой и чашки
            let c = V(0.045, 0.047, 0.06);
            let w = if p.skin == skin::ROBOT { 0.86 } else { 0.84 };
            v.push(Part::ring(V(0.0, 0.14, 0.0), w + 0.03, 0.055, 1.42, c).shine(0.8, 50.0));
            for s in [-1.0f32, 1.0] {
                v.push(Part::cyl(V(s * (w + 0.02), 0.06, 0.04), 0.20, 0.05, 0.045, c).rot(0.0, 0.0, PI / 2.0).shine(0.8, 50.0).cast());
                v.push(Part::cyl(V(s * (w + 0.10), 0.06, 0.04), 0.115, 0.02, 0.02, acc).rot(0.0, 0.0, PI / 2.0).glow(0.35).shine(0.8, 50.0));
            }
        }
        6 => {
            // шапка Деда Мороза: мех, загнутый колпак, помпон
            let c = lin(0xE02020);
            v.push(flat(Part::ring(at(0.0, 0.02, 0.0), 0.50, 0.115, PI, WHITE)).shine(0.05, 8.0).cast());
            v.push(Part::limb(at(0.0, 0.10, 0.0), at(0.14 + sway, 0.46, 0.0), 0.44, 0.22, c).shine(0.12, 12.0));
            v.push(Part::limb(at(0.14 + sway, 0.46, 0.0), at(0.52 + sway * 2.0, 0.42, 0.10), 0.22, 0.08, c).shine(0.12, 12.0));
            v.push(Part::ball(at(0.62 + sway * 2.2, 0.36, 0.12), 0.135, WHITE).shine(0.05, 8.0));
        }
        7 => {
            // цветок
            let o = at(-0.38, 0.02, 0.28);
            for i in 0..5 {
                let a = i as f32 * TAU / 5.0 + p.time * 0.3;
                v.push(Part::ell(o + V(a.cos() * 0.13, a.sin() * 0.13, 0.0), V(0.10, 0.10, 0.055), lin(0xFF9FD6)).shine(0.3, 24.0));
            }
            v.push(Part::ball(o + V(0.0, 0.0, 0.05), 0.085, GOLD).shine(0.4, 30.0));
        }
        8 => {
            // шляпа волшебника
            let c = lin(0x4B3FBF);
            v.push(Part::cyl(at(0.0, 0.06, 0.0), 0.68, 0.015, 0.035, c).rot(0.10, 0.0, 0.0).shine(0.25, 20.0).cast());
            v.push(Part::limb(at(0.0, 0.10, 0.0), at(0.05 + sway, 0.56, -0.02), 0.36, 0.17, c).stripes(GOLD).shine(0.25, 20.0));
            v.push(Part::limb(at(0.05 + sway, 0.56, -0.02), at(0.24 + sway * 1.6, 0.86, 0.0), 0.17, 0.03, c).shine(0.25, 20.0));
        }
        9 => {
            // поварской колпак
            v.push(Part::cyl(at(0.0, 0.14, 0.0), 0.38, 0.13, 0.04, WHITE).shine(0.15, 14.0).cast());
            for i in 0..5 {
                let a = i as f32 * TAU / 5.0 + 0.3;
                v.push(Part::ball(at(a.cos() * 0.26, 0.42, a.sin() * 0.26), 0.24, WHITE).shine(0.1, 12.0));
            }
            v.push(Part::ball(at(0.0, 0.52, 0.0), 0.24, WHITE).shine(0.1, 12.0));
        }
        10 => {
            // шапочка выпускника с кисточкой
            let c = V(0.03, 0.035, 0.06);
            v.push(Part::cyl(at(0.0, 0.04, 0.0), 0.42, 0.10, 0.04, c).shine(0.3, 24.0));
            v.push(Part::cube(at(0.0, 0.22, 0.0), V(0.52, 0.015, 0.52), 0.02, c).rot(0.0, PI / 4.0, 0.0).rot(0.16, 0.0, 0.0).shine(0.4, 30.0).cast());
            let e = at(0.56, 0.14, 0.10);
            v.push(Part::limb(at(0.0, 0.26, 0.0), e, 0.018, 0.018, GOLD));
            v.push(Part::limb(e, e + V(sway * 1.4, -0.26, 0.02), 0.025, 0.05, GOLD));
        }
        11 => {
            // нимб
            let o = at(0.0, 0.46 + (p.time * 2.0).sin() * 0.03, 0.0);
            v.push(Part::ring(o, 0.40, 0.055, PI, lin(0xFFE27A)).rot(PI / 2.0 - 0.28, 0.0, 0.0).glow(0.95));
        }
        12 => {
            // ночной колпак
            let c = lin(0x3C64C8);
            v.push(flat(Part::ring(at(0.0, 0.02, 0.0), 0.50, 0.095, PI, WHITE)).shine(0.05, 8.0).cast());
            v.push(Part::limb(at(0.0, 0.08, 0.0), at(0.24, 0.38, 0.0), 0.44, 0.22, c).stripes(WHITE).shine(0.12, 12.0));
            v.push(Part::limb(at(0.24, 0.38, 0.0), at(0.72 + sway, 0.10, 0.12), 0.22, 0.07, c).stripes(WHITE).shine(0.12, 12.0));
            v.push(Part::ball(at(0.80 + sway, 0.0, 0.14), 0.11, WHITE).shine(0.05, 8.0));
        }
        13 => {
            // шапочка с пропеллером
            v.push(Part::ell(at(0.0, -0.08, 0.0), V(0.56, 0.36, 0.54), lin(0xFFD60A)).stripes(lin(0x0A84FF)).shine(0.3, 24.0).cast());
            v.push(Part::limb(at(0.0, 0.26, 0.0), at(0.0, 0.42, 0.0), 0.04, 0.035, STEEL).metal());
            for k in 0..2 {
                let a = p.time * 9.0 + k as f32 * PI;
                v.push(Part::ell(at(0.0, 0.44, 0.0) + turn(V(0.20, 0.0, 0.0), 0.0, a, 0.0), V(0.20, 0.02, 0.075), lin(0xFF453A)).rot(0.25, a, 0.0));
            }
        }
        _ => {}
    }
}

fn glasses(v: &mut Vec<Part>, p: &Pose) {
    if p.glasses == 0 { return; }
    let z = 0.70;
    let (x, y) = (p.look_x * 0.05, EYE_Y + p.look_y * 0.04);
    let c = V(0.02, 0.02, 0.028);
    for s in [-1.0f32, 1.0] {
        let o = V(s * EYE_X + x, y, z - 0.02);
        if p.glasses == 2 {
            v.push(Part::cube(o + V(0.0, -0.01, 0.06), V(0.19, 0.11, 0.015), 0.055, c).rot(0.0, s * 0.30, -s * 0.05).shine(1.6, 110.0).cast());
        } else {
            v.push(Part::ring(o + V(0.0, 0.0, 0.08), 0.235, 0.032, PI, c).rot(0.0, s * 0.30, 0.0).shine(0.9, 60.0));
        }
        v.push(Part::limb(V(s * 0.58 + x, y + 0.03, z - 0.12), V(s * 0.84, y + 0.05, 0.05), 0.03, 0.03, c).shine(0.9, 60.0));
    }
    v.push(Part::limb(V(-0.12 + x, y + 0.03, z + 0.10), V(0.12 + x, y + 0.03, z + 0.10), 0.03, 0.03, c).shine(0.9, 60.0));
}

/// Предмет в лапах. Координаты — от правой лапы или по центру перед животом.
fn prop(v: &mut Vec<Part>, p: &Pose, acc: V) {
    let hand = V(p.rx, p.ry, p.rz);
    let mid = V(0.0, -0.46, 0.86);
    let red = lin(0xFF453A);
    match p.prop {
        1 => {
            // ноутбук крышкой к зрителю
            v.push(Part::cube(mid + V(0.0, -0.18, 0.05), V(0.40, 0.012, 0.24), 0.02, STEEL).shine(0.9, 60.0));
            v.push(Part::cube(mid + V(0.0, 0.05, 0.31), V(0.40, 0.23, 0.010), 0.02, STEEL).rot(0.28, 0.0, 0.0).shine(0.9, 60.0));
            v.push(Part::ball(mid + V(0.0, 0.05, 0.31), 0.05, acc).glow(0.9));
        }
        2 => {
            // чашка с ручкой
            let o = hand + V(0.02, 0.06, 0.16);
            v.push(Part::cyl(o, 0.135, 0.12, 0.03, WHITE).shine(1.0, 70.0).cast());
            v.push(Part::cyl(o + V(0.0, 0.145, 0.0), 0.11, 0.004, 0.006, V(0.10, 0.035, 0.012)).shine(0.8, 60.0));
            v.push(Part::ring(o + V(0.19, 0.0, 0.0), 0.075, 0.026, PI, WHITE).shine(1.0, 70.0));
            v.push(Part::ball(o + V(0.0, 0.0, 0.135), 0.05, red).shine(0.5, 40.0));
        }
        3 => {
            // геймпад
            let c = V(0.06, 0.062, 0.08);
            v.push(Part::cube(mid, V(0.24, 0.085, 0.03), 0.05, c).shine(0.7, 50.0).cast());
            for s in [-1.0f32, 1.0] {
                v.push(Part::limb(mid + V(s * 0.25, 0.0, 0.0), mid + V(s * 0.33, -0.18, 0.02), 0.10, 0.07, c).shine(0.7, 50.0));
                v.push(Part::ball(mid + V(s * 0.12, -0.04, 0.09), 0.042, V(0.2, 0.2, 0.24)).shine(0.7, 50.0));
            }
            for (i, k) in [0x30D158u32, 0xFF453A, 0x0A84FF, 0xFFD60A].iter().enumerate() {
                let a = i as f32 * PI / 2.0 + 0.8;
                v.push(Part::ball(mid + V(0.25 + a.cos() * 0.055, 0.05 + a.sin() * 0.055, 0.085), 0.026, lin(*k)).glow(0.5));
            }
        }
        4 => {
            // раскрытая книга
            for s in [-1.0f32, 1.0] {
                v.push(Part::cube(mid + V(s * 0.21, 0.02, 0.06), V(0.20, 0.25, 0.012), 0.015, acc * 0.7).rot(0.0, -s * 0.42, 0.0).shine(0.4, 30.0));
                v.push(Part::cube(mid + V(s * 0.20, 0.02, 0.02), V(0.18, 0.23, 0.02), 0.01, WHITE).rot(0.0, -s * 0.42, 0.0).shine(0.1, 10.0));
            }
        }
        5 => {
            // микрофон
            let o = hand + V(-0.02, 0.10, 0.10);
            v.push(Part::limb(o + V(0.0, -0.26, 0.0), o, 0.045, 0.065, V(0.05, 0.05, 0.065)).shine(0.7, 50.0));
            v.push(Part::ball(o + V(0.0, 0.08, 0.0), 0.125, STEEL).metal());
        }
        6 => {
            // лупа
            let o = hand + V(0.10, 0.30, 0.16);
            v.push(Part::limb(hand + V(0.0, 0.0, 0.08), o + V(-0.06, -0.19, 0.0), 0.05, 0.045, V(0.16, 0.06, 0.025)).shine(0.6, 40.0));
            v.push(Part::ring(o, 0.20, 0.035, PI, GOLD).metal());
            v.push(Part::cyl(o, 0.18, 0.006, 0.008, V(0.45, 0.75, 0.95)).rot(PI / 2.0, 0.0, 0.0).shine(1.6, 110.0));
        }
        7 => {
            // зонт над головой
            let top = V(hand.0 * 0.45, 1.06, 0.12);
            v.push(Part::limb(hand + V(0.0, -0.05, 0.05), top, 0.028, 0.028, STEEL).metal());
            v.push(Part::new(Kind::Dome, top - V(0.0, 0.04, 0.0), V(0.92, 0.46, 0.86), acc).stripes(WHITE).shine(0.4, 30.0).cast());
            v.push(Part::limb(top + V(0.0, 0.40, 0.0), top + V(0.0, 0.54, 0.0), 0.03, 0.02, STEEL).metal());
        }
        8 => {
            // подарок
            let o = mid + V(0.0, 0.02, 0.04);
            v.push(Part::cube(o, V(0.21, 0.18, 0.16), 0.03, acc).shine(0.5, 40.0).cast());
            v.push(Part::cube(o, V(0.05, 0.185, 0.165), 0.032, WHITE).shine(0.4, 30.0));
            for s in [-1.0f32, 1.0] { v.push(Part::ell(o + V(s * 0.10, 0.26, 0.0), V(0.11, 0.065, 0.06), WHITE).rot(0.0, 0.0, s * 0.4).shine(0.4, 30.0)); }
        }
        9 => {
            // гантель
            let o = hand + V(0.0, 0.04, 0.08);
            v.push(Part::limb(o - V(0.24, 0.0, 0.0), o + V(0.24, 0.0, 0.0), 0.04, 0.04, STEEL).metal());
            for s in [-1.0f32, 1.0] { v.push(Part::cyl(o + V(s * 0.27, 0.0, 0.0), 0.17, 0.05, 0.03, V(0.05, 0.05, 0.065)).rot(0.0, 0.0, PI / 2.0).shine(0.6, 40.0)); }
        }
        10 => {
            // фотоаппарат
            let o = mid + V(0.0, 0.06, 0.02);
            v.push(Part::cube(o, V(0.25, 0.15, 0.07), 0.035, V(0.05, 0.05, 0.065)).shine(0.6, 40.0).cast());
            v.push(Part::cyl(o + V(0.0, -0.01, 0.12), 0.115, 0.05, 0.02, STEEL).rot(PI / 2.0, 0.0, 0.0).metal());
            v.push(Part::ball(o + V(0.0, -0.01, 0.13), 0.085, V(0.02, 0.03, 0.08)).shine(2.0, 120.0));
            v.push(Part::ball(o + V(0.18, 0.11, 0.10), 0.032, red).glow(0.9));
        }
        11 => {
            // щит с галочкой
            let o = mid + V(-0.34, 0.12, 0.02);
            v.push(Part::ell(o, V(0.31, 0.36, 0.10), STEEL).metal().cast());
            v.push(Part::ell(o + V(0.0, 0.0, 0.03), V(0.25, 0.30, 0.10), acc).shine(0.9, 60.0));
            v.push(Part::limb(o + V(-0.10, 0.0, 0.125), o + V(-0.02, -0.09, 0.13), 0.028, 0.028, WHITE).glow(0.3));
            v.push(Part::limb(o + V(-0.02, -0.09, 0.13), o + V(0.12, 0.11, 0.115), 0.028, 0.028, WHITE).glow(0.3));
        }
        12 => {
            // яблоко (угощение)
            let o = hand + V(-0.02, 0.10, 0.12);
            v.push(Part::ell(o, V(0.17, 0.16, 0.17), red).shine(1.0, 70.0));
            v.push(Part::limb(o + V(0.0, 0.14, 0.0), o + V(0.03, 0.24, 0.0), 0.016, 0.014, V(0.08, 0.04, 0.015)));
            v.push(Part::ell(o + V(0.09, 0.22, 0.0), V(0.08, 0.02, 0.04), lin(0x30D158)).rot(0.0, 0.0, 0.5));
        }
        13 => {
            // воздушный шарик на ниточке
            let o = hand + V(0.16 + (p.time * 1.3).sin() * 0.05, 1.05, 0.0);
            v.push(Part::limb(hand, o + V(0.0, -0.26, 0.0), 0.010, 0.010, WHITE));
            v.push(Part::ell(o, V(0.25, 0.30, 0.25), acc).shine(1.3, 90.0));
        }
        14 => {
            // телефон
            let o = hand + V(-0.10, 0.12, 0.14);
            v.push(Part::cube(o, V(0.12, 0.22, 0.012), 0.025, V(0.04, 0.04, 0.055)).rot(0.15, 0.35, 0.10).shine(1.4, 110.0));
        }
        _ => {}
    }
}

// ---------------------------------------------------------------- лицо

const EYE_X: f32 = 0.335;
const EYE_Y: f32 = 0.10;

fn ell2(x: f32, y: f32, a: f32, b: f32) -> f32 {
    let k0 = hyp(x / a, y / b);
    let k1 = hyp(x / (a * a), y / (b * b));
    if k1 < 1e-5 { -a.min(b) } else { k0 * (k0 - 1.0) / k1 }
}
/// Дуга-штрих: от (−w, 0) до (w, 0), середина поднята на h, толщина 2·t.
fn arc(x: f32, y: f32, w: f32, h: f32, t: f32) -> f32 {
    let c = x.clamp(-w, w);
    let f = h * (1.0 - (c / w) * (c / w));
    let k = -2.0 * h * c / (w * w);
    hyp(x - c, (y - f) / (1.0 + k * k).sqrt()) - t
}
fn seg(x: f32, y: f32, a: (f32, f32), b: (f32, f32), t: f32) -> f32 {
    let (px, py, bx, by) = (x - a.0, y - a.1, b.0 - a.0, b.1 - a.1);
    let h = ((px * bx + py * by) / (bx * bx + by * by)).clamp(0.0, 1.0);
    hyp(px - bx * h, py - by * h) - t
}
/// Сердечко высотой около 1 (остриё внизу, в нуле).
fn heart(x: f32, y: f32) -> f32 {
    let x = x.abs();
    if x + y > 1.0 { return hyp(x - 0.25, y - 0.75) - 0.35355; }
    let a = x * x + (y - 1.0) * (y - 1.0);
    let m = 0.5 * (x + y).max(0.0);
    a.min((x - m) * (x - m) + (y - m) * (y - m)).sqrt() * (x - y).signum()
}
/// Пятиконечная звезда: r — лучи, k — доля радиуса впадин.
fn star(x: f32, y: f32, r: f32, k: f32) -> f32 {
    let an = PI / 5.0;
    let a = (x.atan2(y) + an).rem_euclid(2.0 * an) - an;
    let l = hyp(x, y);
    let (px, py) = (l * a.sin().abs(), l * a.cos());
    let (ex, ey) = (an.sin() * r * k, an.cos() * r * k - r);
    let (qx, qy) = (px, py - r);
    let h = ((qx * ex + qy * ey) / (ex * ex + ey * ey)).clamp(0.0, 1.0);
    let d = hyp(qx - ex * h, qy - ey * h);
    if qx * ey - qy * ex < 0.0 { d } else { -d }
}

struct Skin { col: V, spec: f32, gloss: f32, emit: f32, bump: V }

fn put(s: &mut Skin, col: V, k: f32, spec: f32, gloss: f32) {
    if k <= 0.0 { return; }
    s.col = s.col.mix(col, k);
    s.spec += (spec - s.spec) * k;
    s.gloss += (gloss - s.gloss) * k;
}

/// Узор и лицо в точке `p` на передней стороне тела. `w` — полпикселя в единицах модели (мягкость краёв).
fn face(sc: &Scene, p: V, w: f32) -> Skin {
    use skin::*;
    let pose = &sc.pose;
    let sk = pose.skin;
    let aa = |d: f32| (0.5 - d / (2.0 * w)).clamp(0.0, 1.0);
    let mut s = Skin { col: sc.base, spec: if sk == ROBOT { 0.9 } else { 0.55 }, gloss: 46.0, emit: 0.0, bump: V::default() };
    if p.2 < 0.05 { return s; }
    let front = step(0.05, 0.22, p.2);
    let (u, v) = (p.0 - pose.look_x * 0.05, p.1 - pose.look_y * 0.04);
    let light = sc.base.mix(WHITE, 0.62);

    // окрас
    match sk {
        CAT => {
            put(&mut s, light, step(0.04, -0.04, ell2(u, v + 0.20, 0.34, 0.20)) * front, 0.4, 36.0);
            for (x, l) in [(0.0f32, 0.20f32), (-0.15, 0.14), (0.15, 0.14)] {
                put(&mut s, sc.base * 0.45, aa(seg(p.0, p.1, (x, 0.66), (x * 0.86, 0.66 - l), 0.032)) * 0.8 * front, 0.4, 36.0);
            }
        }
        BUNNY | DINO => put(&mut s, light, step(0.05, -0.05, ell2(p.0, p.1 + 0.46, 0.44, 0.30)) * front * 0.9, 0.4, 36.0),
        FOX => {
            // белые щёки и грудка
            let d = ell2(u.abs() - 0.34, v + 0.30, 0.42, 0.34).min(ell2(u, v + 0.28, 0.20, 0.26));
            put(&mut s, WHITE, step(0.02, -0.02, d) * front, 0.35, 30.0);
        }
        PANDA => {
            for side in [-1.0f32, 1.0] {
                let (x, y) = (u - side * (EYE_X + 0.02), v - EYE_Y + 0.02);
                let (n, c) = (0.5 * side).sin_cos();
                put(&mut s, BLACK, aa(ell2(x * c - y * n, x * n + y * c, 0.20, 0.27)) * front, 0.4, 36.0);
            }
        }
        PENGUIN => {
            let d = ell2(u.abs() - 0.28, v - 0.08, 0.34, 0.36).min(ell2(p.0, p.1 + 0.34, 0.56, 0.48));
            put(&mut s, WHITE, step(0.012, -0.012, d) * front, 0.4, 36.0);
        }
        ROBOT => {
            // экран вместо лица
            let d = hyp((u.abs() - 0.47).max(0.0), ((v - 0.04).abs() - 0.22).max(0.0)) - 0.15;
            put(&mut s, V(0.09, 0.095, 0.12), aa(d - 0.035) * front, 0.9, 50.0);
            put(&mut s, V(0.006, 0.008, 0.016), aa(d) * front, 1.5, 120.0);
        }
        _ => {}
    }
    let led = sk == ROBOT;
    let ink = if led { lin(pose.accent).mix(WHITE, 0.25) } else { DARK };
    let lit = |s: &mut Skin, k: f32| if led { s.emit += (1.0 - s.emit) * k; };

    // румянец
    if pose.blush > 0.01 {
        for side in [-1.0f32, 1.0] {
            let d = hyp((u - side * 0.54) / 0.17, (v + 0.10) / 0.115);
            let k = (1.0 - step(0.35, 1.15, d)) * pose.blush.min(1.0) * 0.8 * front;
            let (spec, gloss) = (s.spec, s.gloss);
            put(&mut s, if led { lin(0xFF5A8A) } else { V(1.0, 0.16, 0.26).mix(sc.base, 0.15) }, k, spec, gloss);
            lit(&mut s, k * 0.6);
        }
    }

    // глаза
    let er = 0.165 * pose.eye * if sk == ALIEN { 1.32 } else { 1.0 };
    for side in [-1.0f32, 1.0] {
        let (kind, open) = if side < 0.0 { (pose.eye_l, pose.open_l) } else { (pose.eye_r, pose.open_r) };
        let (x, y) = (u - side * EYE_X, v - EYE_Y);
        if x.abs() > er * 2.2 || y.abs() > er * 2.6 { continue; }
        let pen = 0.044f32.max(w * 1.1);
        // у панды линии глаз должны читаться на чёрном пятне
        let line = if sk == PANDA { WHITE } else { ink };
        let stroke = |s: &mut Skin, d: f32| { let k = aa(d) * front; put(s, line, k, 0.4, 40.0); lit(s, k); };
        match kind {
            1 => stroke(&mut s, arc(x, y + er * 0.35, er * 0.95, er, pen)),
            2 => stroke(&mut s, arc(x, y + er * 0.05, er * 0.95, -er * 0.65, pen)),
            3 | 4 => {
                let d = if kind == 3 { heart(x / (er * 1.7), y / (er * 1.7) + 0.55) * er * 1.7 } else { star(x, y, er * 1.45, 0.50) };
                let k = aa(d) * front;
                put(&mut s, if kind == 3 { lin(0xFF2D55) } else { lin(0xFFC400) }, k, 1.1, 70.0);
                s.bump = s.bump.mix(V(x / er, y / er, 0.0) * 0.7, k);
                lit(&mut s, k);
                if kind == 4 { s.emit += 0.25 * k; }
            }
            5 => {
                let r = hyp(x, y);
                let pitch = er * 0.46;
                let a = (r / pitch - side * (y.atan2(x) + pose.time * 7.0 * side) / TAU).rem_euclid(1.0) - 0.5;
                stroke(&mut s, (a.abs() * pitch - pen * 0.62).max(r - er * 1.15));
            }
            6 => stroke(&mut s, seg(x * side, y, (er * 0.75, er * 0.62), (-er * 0.55, 0.0), pen).min(seg(x * side, y, (er * 0.75, -er * 0.62), (-er * 0.55, 0.0), pen))),
            7 => stroke(&mut s, seg(x, y, (-er * 0.95, 0.0), (er * 0.95, 0.0), pen)),
            8 => stroke(&mut s, seg(x, y, (-er * 0.7, -er * 0.7), (er * 0.7, er * 0.7), pen).min(seg(x, y, (-er * 0.7, er * 0.7), (er * 0.7, -er * 0.7), pen))),
            _ => {
                let (rx, ry) = (er * 0.94, (er * 1.16 * open).max(pen * 0.75));
                let top = ry * (1.0 - 1.75 * pose.lid) + pose.lid_ang * x * side;
                let bot = -ry * (1.0 - 1.3 * pose.lower) + x * x * 1.2 * pose.lower;
                let d = ell2(x, y, rx, ry).max(y - top).max(bot - y);
                let k = aa(d) * front;
                if k <= 0.0 { continue; }
                if led { put(&mut s, ink, k, 0.5, 40.0); lit(&mut s, k); continue; }
                if kind == 9 {
                    // распахнутые от страха: белок, ободок и крошечный зрачок
                    put(&mut s, DARK, k, 0.8, 80.0);
                    put(&mut s, WHITE, aa(d + pen * 0.7) * front, 1.0, 90.0);
                    put(&mut s, DARK, aa(hyp(x - pose.look_x * er * 0.4, y - pose.look_y * er * 0.4) - er * 0.30) * front, 1.0, 90.0);
                } else {
                    // тёмный глаз с подсветкой снизу, как у фигурки
                    let g = step(0.5, -1.0, y / ry) * 0.75;
                    put(&mut s, DARK.mix(sc.base.mix(V(0.25, 0.4, 0.9), 0.35) * 0.55, g), k, 1.2, 110.0);
                    if open > 0.3 {
                        let (hx, hy) = (-rx * 0.30 + pose.look_x * 0.02, ry * 0.36 + pose.look_y * 0.02);
                        put(&mut s, V(2.0, 2.0, 2.0), aa(ell2(x - hx, y - hy, rx * 0.36, ry * 0.31)) * k, 0.0, 20.0);
                        put(&mut s, V(1.2, 1.2, 1.3), aa(hyp(x - rx * 0.36, y + ry * 0.42) - rx * 0.15) * k, 0.0, 20.0);
                    }
                }
                s.bump = s.bump.mix(V(x / rx, y / ry, 0.0) * 0.55, k);
            }
        }
    }

    // брови
    if pose.brow > 0.02 {
        for side in [-1.0f32, 1.0] {
            let ang = if side < 0.0 { pose.brow_l } else { pose.brow_r };
            let x = (u - side * EYE_X) * side;
            let y = v - EYE_Y - er * 1.16 - 0.095 - pose.brow_y * 0.12 - ang * x * 0.9;
            let k = aa(arc(x, y, 0.135, 0.030, 0.034f32.max(w))) * pose.brow.min(1.0) * front;
            put(&mut s, if led { ink } else if sk == PANDA { BLACK } else { sc.base * 0.10 }, k, 0.3, 30.0);
            lit(&mut s, k);
        }
    }

    if pose.mouth_w > 0.005 { mouth(&mut s, sc, u, v, w, front, ink, led); }
    s
}

#[allow(clippy::too_many_arguments)]
fn mouth(s: &mut Skin, sc: &Scene, u: f32, v: f32, w: f32, front: f32, ink: V, led: bool) {
    use skin::*;
    let (pose, sk) = (&sc.pose, sc.pose.skin);
    let aa = |d: f32| (0.5 - d / (2.0 * w)).clamp(0.0, 1.0);
    let mw = pose.mouth_w;
    let (x, y) = (u - pose.mouth_x * 0.10, v + 0.185);
    let c = x.clamp(-mw, mw);
    let n = c / mw;
    // кошачья улыбка «ω» — пока рот закрыт
    let omega = if matches!(sk, CAT | BUNNY | PANDA | FOX) { (1.0 - pose.mouth_o * 3.0).max(0.0) * pose.mouth_c.clamp(0.0, 1.0) } else { 0.0 };
    let mid = pose.mouth_c * mw * 0.62 * (n * n - 0.45) * (1.0 - omega) - omega * (0.055 * (n * PI).sin().abs() - 0.02)
        + pose.mouth_wave * 0.035 * (c * 34.0).sin();
    let slope = (2.0 * pose.mouth_c * 0.62 * n * (1.0 - omega)).abs() + omega * 0.6 + pose.mouth_wave * 0.7;
    let half = pose.mouth_o * 0.30 * (1.0 - n * n).max(0.0).sqrt();
    let smile = pose.mouth_c.max(0.0);
    let (hi, lo) = (mid + half * (0.5 - 0.42 * smile), mid - half * (0.8 + 0.4 * smile));
    let pen = 0.034f32.max(w);
    let dy = (y - hi).max(lo - y) / (1.0 + slope * slope).sqrt();
    let dx = x.abs() - mw;
    let d = if dx > 0.0 { hyp(dx, dy.max(0.0)) } else { dy } - pen;
    let k = aa(d) * front;
    if k > 0.0 {
        let open = half > 0.03 && !led;
        let col = if led { ink } else if open { V(0.11, 0.010, 0.020) } else if sk == PANDA { DARK } else { sc.base.mix(DARK, 0.93) };
        put(s, col, k, 0.3, 30.0);
        if led { s.emit += (1.0 - s.emit) * k * if pose.mouth_o > 0.05 && d < -0.03 { 0.35 } else { 1.0 }; }
        if open {
            let fill = |e: f32| aa(d + pen * 0.55).min(aa(e)) * front;
            if pose.tongue > 0.01 { put(s, V(0.95, 0.20, 0.26), fill(ell2(x, y - lo, mw * 0.72, half * 0.95 * pose.tongue)), 0.9, 60.0); }
            if pose.teeth > 0.01 { put(s, WHITE, fill(hi - half * 0.36 * pose.teeth - y), 0.9, 70.0); }
        }
    }
    if sk == BUNNY && pose.mouth_o < 0.25 {
        let d = ((x.abs() - 0.034).abs() - 0.026).max((y + 0.115).abs() - 0.045);
        put(s, WHITE, aa(d - 0.006) * front, 0.8, 60.0);
    }
}

// ---------------------------------------------------------------- луч и свет

const CAM: f32 = 7.0;
const KEY: V = V(-0.4767, 0.6674, 0.5721);

/// Расстояние до сцены в модели среди близких к лучу тел; вторым — кто ближе.
#[inline(always)]
fn map(parts: &[Part], live: &[u8], p: V, time: f32) -> (f32, usize) {
    let (mut d, mut at, mut soft, mut sat, mut near) = (1e9f32, 0usize, 1e9f32, 0usize, 1e9f32);
    for &i in live {
        let q = &parts[i as usize];
        // тело целиком дальше уже найденного — точное расстояние не нужно
        let (c, far) = (p - q.bc, q.br + if q.blend > 0.0 { soft + q.blend } else { d.min(soft) });
        if far > 0.0 && c.dot(c) > far * far { continue; }
        let e = q.dist(p, time);
        if q.blend > 0.0 {
            if e < near { near = e; sat = i as usize; }
            let h = (q.blend - (soft - e).abs()).max(0.0) / q.blend;
            soft = soft.min(e) - h * h * q.blend * 0.25;
        } else if e < d {
            d = e;
            at = i as usize;
        }
    }
    if soft < d { (soft, sat) } else { (d, at) }
}

/// Цвет (B, G, R, A с умноженной прозрачностью, уже в экранной гамме) и расстояние до поверхности.
type Hit = ([f32; 4], f32);
const MISS: Hit = ([0.0; 4], 1e9);

/// Один луч через точку (x, y) на плоскости модели; `near` — откуда начинать, если соседи уже посчитаны.
fn ray(sc: &Scene, x: f32, y: f32, near: f32) -> Hit {
    let mut live = [0u8; 64];
    let mut n = 0;
    let dir = V(x, y, -CAM).norm();
    let eye = V(0.0, 0.0, CAM);
    let (mut from, mut to) = (1e9f32, 0.0f32);
    for (i, q) in sc.parts.iter().enumerate() {
        let (dx, dy) = (x - q.sx, y - q.sy);
        if dx * dx + dy * dy > q.sr * q.sr || n == 64 { continue; }
        live[n] = i as u8;
        n += 1;
        let b = (q.wc - eye).dot(dir);
        from = from.min(b - q.sr);
        to = to.max(b + q.sr);
    }
    if n == 0 { return MISS; }
    let live = &live[..n];
    let time = sc.pose.time;
    let back = |v: V| V(sc.r[0].dot(v) / sc.s.0, sc.r[1].dot(v) / sc.s.1, sc.r[2].dot(v) / sc.s.2);
    let (o, d) = (back(eye - sc.t), back(dir));
    let mut t = from.max(near);
    if near > from && map(&sc.parts, live, o + d * t, time).0 < 0.0 { t = from; }
    let eps = (sc.px * 0.25).clamp(0.0015, 0.012);
    let mut hit = None;
    for _ in 0..48 {
        let (e, at) = map(&sc.parts, live, o + d * t, time);
        if e < eps { hit = Some(at); break; }
        t += e * sc.smin * 0.96;
        if t > to { break; }
    }
    let Some(at) = hit else { return MISS };
    let p = o + d * t;
    let q = &sc.parts[at];
    // кто из слитых тел рядом: только они влияют на нормаль и цвет
    let (mut close, mut dist, mut m) = ([0u8; 64], [0.0f32; 64], 0);
    if q.blend > 0.0 {
        for &i in live {
            let z = &sc.parts[i as usize];
            let (c, far) = (p - z.bc, z.br + 0.24);
            if z.blend <= 0.0 || c.dot(c) > far * far { continue; }
            let e = z.dist(p, time).max(0.0);
            if e < 0.22 { (close[m], dist[m]) = (i, e); m += 1; }
        }
    }
    let close = &close[..m];
    let g = if q.kind == Kind::Ell && m <= 1 {
        // одинокий эллипсоид — нормаль по формуле
        let l = p - q.pos;
        let l = V(q.ax.dot(l), q.ay.dot(l), q.az.dot(l)).over(q.a * q.a);
        q.ax * l.0 + q.ay * l.1 + q.az * l.2
    } else {
        // по четырём точкам рядом
        let h = 0.004f32.max(sc.px * 0.35);
        let mut g = V::default();
        for e in [V(1.0, -1.0, -1.0), V(-1.0, -1.0, 1.0), V(-1.0, 1.0, -1.0), V(1.0, 1.0, 1.0)] {
            g += e * if m > 1 { map(&sc.parts, close, p + e * h, time).0 } else { q.dist(p + e * h, time) };
        }
        g
    };
    let g = g.over(sc.s);
    let mut nrm = (sc.r[0] * g.0 + sc.r[1] * g.1 + sc.r[2] * g.2).norm();
    if nrm.dot(dir) > 0.0 { nrm = (nrm - dir * nrm.dot(dir)).norm(); }

    // чем покрашено: у слитых тел цвета перетекают
    let mut s = Skin { col: q.col, spec: q.spec, gloss: q.gloss, emit: q.emit, bump: V::default() };
    if q.blend > 0.0 {
        let (mut sum, mut col, mut k_body) = (1e-6f32, V::default(), 0.0f32);
        for (&i, &e) in close.iter().zip(&dist) {
            let z = &sc.parts[i as usize];
            let k = (-e * 46.0).exp();
            sum += k;
            if z.body { k_body = k } else { col += z.col * k; }
        }
        if k_body > 0.02 * sum {
            let f = face(sc, p, sc.px * 0.62);
            s = Skin { col: (col + f.col * k_body) * (1.0 / sum), emit: f.emit * k_body / sum, ..f };
        } else {
            s.col = col * (1.0 / sum);
        }
    } else if q.stripe != q.col {
        // полоски: вдоль оси конуса, по дольке купола или кольца
        let l = p - q.pos;
        let (a, b, c) = (q.ax.dot(l), q.ay.dot(l), q.az.dot(l));
        let f = match q.kind { Kind::Cone => b * 5.5 + a * 1.6, Kind::Ring => b.atan2(a) * 14.0 / TAU, _ => c.atan2(a) * 8.0 / TAU };
        s.col = s.col.mix(q.stripe, step(0.27, 0.23, (f - f.floor() - 0.5).abs()));
    }
    if s.bump != V::default() { nrm = (nrm + sc.r[0] * s.bump.0 + sc.r[1] * s.bump.1).norm(); }

    // тень и затемнение от соседних предметов: считаем их шарами
    let world = eye + dir * t;
    let (mut shade, mut occ) = (1.0f32, 1.0f32);
    for z in sc.parts.iter() {
        if std::ptr::eq(z, q) || z.body || z.kind == Kind::Ring || (q.blend > 0.0 && z.blend > 0.0 && !z.cast) { continue; }
        let c = z.wc - world;
        let l2 = c.dot(c);
        let r = z.br * 0.62;
        if l2 > r * r * 36.0 { continue; }
        occ *= 1.0 - (nrm.dot(c) / l2.sqrt().max(1e-4)).max(0.0) * (r * r / l2.max(r * r)) * 0.5;
        if z.cast {
            let k = c.dot(KEY);
            if k > 0.0 { shade *= 1.0 - 0.45 * (1.0 - step(r * 0.55, r * 1.5, (l2 - k * k).max(0.0).sqrt())); }
        }
    }
    (light(&s, q, nrm, dir, shade, occ, sc, world, p), t)
}

#[allow(clippy::too_many_arguments)]
fn light(s: &Skin, q: &Part, n: V, dir: V, shade: f32, occ: f32, sc: &Scene, world: V, p: V) -> [f32; 4] {
    let base = s.col;
    let v = -dir;
    let wrap = ((n.dot(KEY) + 0.38) / 1.38).max(0.0);
    let wrap = wrap * wrap.sqrt().sqrt() * shade;
    let sky = n.1 * 0.5 + 0.5;
    // ближе к «полу» темнее
    let floor = 0.72 + 0.28 * step(-0.95, -0.25, world.1 - sc.pose.y);
    let amb = (V(0.36, 0.40, 0.52) * sky + V(0.22, 0.17, 0.17) * (1.0 - sky)) * (occ * floor);
    // в тени цвет гуще, а не серее
    let rich = base * base.mix(V(1.0, 1.0, 1.0), 0.45);
    let mut c = base.mix(rich, (1.0 - wrap).clamp(0.0, 1.0)) * (V(1.04, 0.99, 0.92) * wrap + amb);
    let ndv = n.dot(v).clamp(0.0, 1.0);
    // просвечивающий мягкий край
    let rim = (1.0 - ndv).powi(3) * (0.35 + 0.65 * sky) * occ;
    c += base.mix(WHITE, 0.45) * (rim * if q.metal > 0.0 { 0.25 } else { 0.50 });
    if s.spec > 0.0 {
        let nh = n.dot((KEY + v).norm());
        let spot = if nh > 0.75 { nh.powf(s.gloss * 1.6) * 0.75 } else { 0.0 };
        // отражение окна: мягкий прямоугольник света сверху слева и узкая полоса снизу справа
        let r = dir - n * (2.0 * n.dot(dir));
        let win = step(0.16, 0.06, (r.0 + 0.46).abs() - 0.13) * step(0.16, 0.06, (r.1 - 0.70).abs() - 0.12) * if r.2 > -0.2 { 1.0 } else { 0.0 };
        let low = step(0.30, 0.0, (r.1 + 0.55).abs()) * step(0.1, 0.8, r.0) * 0.14;
        let fres = (0.45 + 0.55 * (1.0 - ndv).powi(4)).max(0.6);
        let tone = if q.metal > 0.0 { base.mix(WHITE, 0.4) * 1.5 } else { V(1.0, 1.0, 1.0) };
        c += tone * ((spot + win * 0.55 * fres + low) * s.spec * (0.4 + 0.6 * shade));
        if q.metal > 0.0 { c += base * (step(-0.2, 0.5, r.1) * 0.55); }
    }
    c = c.mix(base * 1.7 + V(0.05, 0.05, 0.05), s.emit.min(1.0));
    let mut a = sc.pose.alpha.clamp(0.0, 1.0);
    if sc.pose.skin == skin::GHOST && q.blend > 0.0 { a *= 0.96 - 0.50 * step(-0.15, -0.95, p.1); }
    // плавное сжатие ярких мест и экранная гамма (корни вместо степени: в разы быстрее, на глаз не отличить)
    let map = |x: f32| {
        let x = x * 1.12;
        let a = ((x * (1.0 + x * 0.12)) / (1.0 + x * 0.42)).max(0.0).sqrt();
        let (b, c) = (a.sqrt(), a.sqrt().sqrt());
        (0.585_122_4 * a + 0.783_140_4 * b - 0.368_262_7 * c).clamp(0.0, 1.0)
    };
    [map(c.2) * a, map(c.1) * a, map(c.0) * a, a]
}

// ---------------------------------------------------------------- значки вокруг

/// 0 сердце, 1 звезда, 2 нота, 3 «z», 4 конфетти, 5 капля, 6 искра, 7 «?», 8 «!», 9 молния, 10 снежинка, 11 пузырь, 12 злость, 13 облачко, 14 плюс.
fn glyph(kind: i32, x: f32, y: f32) -> f32 {
    match kind {
        0 => heart(x * 0.62, y * 0.62 + 0.52) / 0.62,
        1 => star(x, y, 1.0, 0.5),
        2 => {
            let (hx, hy) = (x + 0.28, y + 0.62);
            ell2(hx * 0.95 - hy * 0.3, hy * 0.95 + hx * 0.3, 0.36, 0.27).min(seg(x, y, (0.04, -0.58), (0.04, 0.80), 0.08)).min(seg(x, y, (0.04, 0.80), (0.52, 0.42), 0.12))
        }
        3 => seg(x, y, (-0.55, 0.6), (0.55, 0.6), 0.13).min(seg(x, y, (0.55, 0.6), (-0.55, -0.6), 0.13)).min(seg(x, y, (-0.55, -0.6), (0.55, -0.6), 0.13)),
        4 => (x.abs() - 0.62).max(y.abs() - 0.40) - 0.08,
        5 => {
            // круглый низ, заострённый верх
            let k = step(-0.3, 1.0, y);
            (hyp(x / (1.0 - 0.94 * k), (y + 0.35).min(0.0)) - 0.55).max(y - 1.0) * 0.6
        }
        6 | 11 => hyp(x, y) - 0.9,
        7 => {
            let a = x.atan2(y - 0.38);
            let bow = if (-1.9..2.3).contains(&a) { (hyp(x, y - 0.38) - 0.40).abs() - 0.14 } else { hyp(x + 0.37, y - 0.26) - 0.14 };
            bow.min(seg(x, y, (0.16, 0.02), (0.0, -0.32), 0.14)).min(hyp(x, y + 0.78) - 0.17)
        }
        8 => seg(x, y, (0.0, 0.80), (0.0, -0.15), 0.17).min(hyp(x, y + 0.68) - 0.19),
        9 => seg(x, y, (0.28, 0.92), (-0.30, 0.0), 0.14).min(seg(x, y, (-0.30, 0.02), (0.30, 0.02), 0.14)).min(seg(x, y, (0.30, 0.0), (-0.28, -0.92), 0.14)),
        10 => {
            let mut d = hyp(x, y) - 0.22;
            for i in 0..3 {
                let (s, c) = (i as f32 * PI / 3.0).sin_cos();
                d = d.min(seg(x, y, (-s * 0.85, -c * 0.85), (s * 0.85, c * 0.85), 0.09));
            }
            d
        }
        12 => {
            let (x, y) = (x.abs(), y.abs());
            seg(x, y, (0.22, 0.75), (0.30, 0.34), 0.12).min(seg(x, y, (0.30, 0.34), (0.75, 0.22), 0.12))
        }
        13 => (hyp(x + 0.3, y + 0.1) - 0.5).min(hyp(x - 0.35, y + 0.05) - 0.45).min(hyp(x, y - 0.3) - 0.5),
        14 => seg(x, y, (-0.7, 0.0), (0.7, 0.0), 0.2).min(seg(x, y, (0.0, -0.7), (0.0, 0.7), 0.2)),
        _ => hyp(x, y) - 0.5,
    }
}

fn bit(px: &mut [[f32; 4]], w: usize, h: usize, p: &Pose, b: &Bit) {
    let f = CAM / (CAM - b.z.clamp(-4.0, 4.0));
    let (cx, cy, r) = (p.cx + b.x * f * p.scale, p.cy - b.y * f * p.scale, b.size * f * p.scale);
    if !(r > 0.3 && r < 4000.0) || !(b.alpha > 0.0) || !cx.is_finite() || !cy.is_finite() || !b.rot.is_finite() { return; }
    let (s, c) = b.rot.sin_cos();
    let span = |m: f32, lim: usize| (((m - r * 1.35).floor().max(0.0)) as usize, ((m + r * 1.35).ceil().clamp(0.0, lim as f32)) as usize);
    let ((x0, x1), (y0, y1)) = (span(cx, w), span(cy, h));
    let col = lin(b.color);
    for y in y0..y1 {
        for x in x0..x1 {
            let (dx, dy) = ((x as f32 + 0.5 - cx) / r, (cy - y as f32 - 0.5) / r);
            let (gx, gy) = (dx * c + dy * s, dy * c - dx * s);
            let d = glyph(b.kind, gx, gy);
            let k = (0.5 - d * r).clamp(0.0, 1.0) * b.alpha.min(1.0);
            if k <= 0.0 { continue; }
            // объём: скруглённый край по наклону расстояния
            let e = 0.02;
            let (nx, ny) = (glyph(b.kind, gx + e, gy) - d, glyph(b.kind, gx, gy + e) - d);
            let (nx, ny) = (nx * c - ny * s, ny * c + nx * s);
            let edge = (1.0 + d / 0.30).clamp(0.0, 1.0);
            let n = V(nx / e * edge, ny / e * edge, 0.75).norm();
            let dif = ((n.dot(KEY) + 0.5) / 1.5).max(0.0);
            let spec = n.dot((KEY + V(0.0, 0.0, 1.0)).norm()).max(0.0).powf(38.0) * 0.7;
            let shine = V(spec, spec, spec);
            let (mut o, mut a) = (col * (0.45 + 0.85 * dif) + shine, k);
            if b.kind == 11 {
                // пузырь: виден ободок и блик
                a = (k * (0.12 + 0.6 * step(0.35, 0.95, hyp(gx, gy)) + spec)).min(1.0);
                o = col * (0.7 + 0.5 * dif) + shine;
            }
            over(&mut px[y * w + x], [o.2, o.1, o.0].map(|v| v.max(0.0).powf(1.0 / 2.2).min(1.0)), a);
        }
    }
}

fn over(d: &mut [f32; 4], c: [f32; 3], a: f32) {
    for i in 0..3 { d[i] = c[i] * a + d[i] * (1.0 - a); }
    d[3] = a + d[3] * (1.0 - a);
}

// ---------------------------------------------------------------- картинка

fn ok(p: &Pose) -> bool {
    // NaN и бесконечности из C# испортили бы картинку или зациклили шаги
    let f = [p.scale, p.cx, p.cy, p.time, p.alpha, p.glow, p.yaw, p.pitch, p.roll, p.x, p.y, p.squash, p.open_l, p.open_r, p.eye, p.look_x, p.look_y, p.lid, p.lid_ang, p.lower,
        p.brow, p.brow_y, p.brow_l, p.brow_r, p.mouth_w, p.mouth_c, p.mouth_o, p.mouth_wave, p.mouth_x, p.tongue, p.teeth, p.blush, p.lx, p.ly, p.lz, p.rx, p.ry, p.rz,
        p.foot_l, p.foot_r, p.ear_l, p.ear_r, p.tail, p.hat_y, p.shadow, p.scarf];
    f.iter().all(|v| v.is_finite() && v.abs() < 1e6) && p.scale > 1.0 && p.eye > 0.05
}

pub fn draw(out: &mut [u32], w: usize, h: usize, p: &Pose, bits: &[Bit]) -> bool {
    if !ok(p) { return false; }
    let sc = build(p);
    let mut body = vec![MISS; w * h];
    let at = |x: f32, y: f32| ((x - p.cx) * sc.px, (p.cy - y) * sc.px);
    // большая картинка — в несколько потоков, маленькая (остров) быстрее в одном
    let jobs = if w * h > 24_000 { std::thread::available_parallelism().map_or(1, |n| n.get()).clamp(1, 4) } else { 1 };
    rows(&mut body, w, h, jobs, |y, line| {
        for (x, o) in line.iter_mut().enumerate() {
            let (a, b) = at(x as f32 + 0.5, y as f32 + 0.5);
            *o = ray(&sc, a, b, 0.0);
        }
    });
    // края и мелкие детали — ещё четырьмя лучами
    let first = body.clone();
    rows(&mut body, w, h, jobs, |y, line| {
        for (x, o) in line.iter_mut().enumerate() {
            let i = y * w + x;
            let (c, t) = first[i];
            let (mut diff, mut lo, mut hi) = (0.0f32, t, t);
            for (ok, j) in [(x > 0, i.wrapping_sub(1)), (x + 1 < w, i + 1), (y > 0, i.wrapping_sub(w)), (y + 1 < h, i + w)] {
                if !ok { continue; }
                let (e, u) = first[j];
                for k in 0..4 { diff = diff.max((c[k] - e[k]).abs()); }
                (lo, hi) = (lo.min(u), hi.max(u));
            }
            // поверхность вокруг ровная (глаз, рот) — луч начинает у самой поверхности, а плавный блик сглаживать незачем
            let flat = hi - lo < 0.3;
            if diff < if flat { 0.10 } else { 0.07 } { continue; }
            let near = if flat { lo - 0.12 } else { 0.0 };
            let mut sum = c;
            // слабый перепад — двумя лучами, контур — четырьмя
            let spots = [(0.125f32, 0.375f32), (0.875, 0.625), (0.375, 0.875), (0.625, 0.125)];
            let spots = if flat && diff < 0.22 { &spots[..2] } else { &spots[..] };
            for &(dx, dy) in spots {
                let (a, b) = at(x as f32 + dx, y as f32 + dy);
                let r = ray(&sc, a, b, near).0;
                for k in 0..4 { sum[k] += r[k]; }
            }
            let k = 1.0 / (spots.len() + 1) as f32;
            o.0 = sum.map(|v| v * k);
        }
    });

    let mut px = vec![[0.0f32; 4]; w * h];
    if p.glow > 0.01 || p.shadow > 0.01 {
        let acc = lin(p.accent);
        let acc = [acc.2, acc.1, acc.0].map(|v| v.powf(1.0 / 2.2).min(1.0));
        let up = p.y.max(0.0);
        for (i, o) in px.iter_mut().enumerate() {
            let (a, b) = at((i % w) as f32 + 0.5, (i / w) as f32 + 0.5);
            if p.glow > 0.01 {
                let k = (1.0 - step(0.45, 1.0, hyp((a - p.x) / 1.35, (b - p.y) / 1.25))) * 0.55 * p.glow.min(1.0);
                if k > 0.003 { over(o, acc, k); }
            }
            if p.shadow > 0.01 {
                let k = (1.0 - step(0.2, 1.0, hyp((a - p.x) / (0.80 - up * 0.3).max(0.2), (b + 0.87) / 0.10))) * 0.42 * p.shadow.min(1.0) / (1.0 + up * 4.0);
                if k > 0.003 { over(o, [0.0; 3], k); }
            }
        }
    }
    for b in bits.iter().filter(|b| b.z < 0.0) { bit(&mut px, w, h, p, b); }
    for (d, (s, _)) in px.iter_mut().zip(&body) {
        let k = 1.0 - s[3];
        for i in 0..4 { d[i] = s[i] + d[i] * k; }
    }
    for b in bits.iter().filter(|b| b.z >= 0.0) { bit(&mut px, w, h, p, b); }
    for (o, c) in out.iter_mut().zip(&px) {
        let q = |v: f32| (v * 255.0 + 0.5).clamp(0.0, 255.0) as u32;
        let a = q(c[3]);
        *o = a << 24 | q(c[2]).min(a) << 16 | q(c[1]).min(a) << 8 | q(c[0]).min(a);
    }
    true
}

fn rows(px: &mut [Hit], w: usize, h: usize, jobs: usize, f: impl Fn(usize, &mut [Hit]) + Sync) {
    if jobs <= 1 {
        for (y, line) in px.chunks_mut(w).enumerate() { f(y, line); }
        return;
    }
    // середина картинки тяжелее краёв — строки раздаются по кругу
    let mut lanes: Vec<Vec<(usize, &mut [Hit])>> = (0..jobs).map(|_| Vec::with_capacity(h / jobs + 1)).collect();
    for (y, line) in px.chunks_mut(w).enumerate() { lanes[y % jobs].push((y, line)); }
    std::thread::scope(|s| {
        let f = &f;
        for lane in lanes { s.spawn(move || for (y, line) in lane { f(y, line); }); }
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    fn pose(size: f32) -> Pose {
        Pose { scale: size * 0.5, cx: size * 0.85, cy: size * 1.05, tint: 0x7AB8FF, accent: 0x30D5FF, alpha: 1.0, squash: 1.0, open_l: 1.0, open_r: 1.0, eye: 1.0,
            mouth_w: 0.13, mouth_c: 0.8, lx: -0.88, ly: -0.32, lz: 0.28, rx: 0.88, ry: -0.32, rz: 0.28, ..Default::default() }
    }

    #[test]
    fn every_look_draws() {
        let (w, h) = (60, 66);
        let mut px = vec![0u32; w * h];
        for sk in 0..10 {
            for hat in 0..14 {
                let p = Pose { skin: sk, hat, prop: hat + 1, glasses: hat % 3, eye_l: hat % 10, eye_r: hat % 10, scarf: 1.0, ..pose(34.0) };
                assert!(draw(&mut px, w, h, &p, &[]));
                let solid = px.iter().filter(|v| *v >> 24 > 200).count();
                assert!(solid > 400, "skin {sk} hat {hat}: {solid}");
                // умноженная прозрачность: цвет не ярче альфы
                assert!(px.iter().all(|v| { let a = v >> 24; (v >> 16 & 255) <= a && (v >> 8 & 255) <= a && (v & 255) <= a }));
            }
        }
    }

    #[test]
    fn bad_numbers_are_refused() {
        let mut px = vec![0u32; 100];
        assert!(!draw(&mut px, 10, 10, &Pose { yaw: f32::NAN, ..pose(10.0) }, &[]));
        assert!(!draw(&mut px, 10, 10, &Pose { scale: 0.0, ..pose(10.0) }, &[]));
        let b = Bit { x: f32::INFINITY, size: f32::NAN, alpha: 1.0, ..Default::default() };
        assert!(draw(&mut px, 10, 10, &pose(10.0), &[b]));
    }

    /// Время большого кадра: cargo test bench -- --ignored --nocapture
    #[test]
    #[ignore]
    fn bench() {
        let (w, h) = (336, 289);
        let mut px = vec![0u32; w * h];
        for sk in [0, 1, 2, 3, 6, 9] {
            let p = Pose { skin: sk, shadow: 1.0, scale: 84.0, cx: 168.0, cy: 185.0, ..pose(84.0) };
            let best = |n: usize, f: &mut dyn FnMut()| (0..n).map(|_| { let t = std::time::Instant::now(); f(); t.elapsed() }).min().unwrap();
            let all = best(20, &mut || { draw(&mut px, w, h, &p, &[]); });
            let sc = build(&p);
            let (mut rays, mut steps) = (0u32, 0.0f32);
            let one = best(5, &mut || { (rays, steps) = (0, 0.0); for y in 0..h { for x in 0..w { let r = ray(&sc, (x as f32 - p.cx) * sc.px, (p.cy - y as f32) * sc.px, 0.0); if r.1 < 1e8 { rays += 1; } steps += r.0[0]; } } });
            println!("skin {sk}: frame {all:?}, one thread without smoothing {one:?}, hits {rays}, per hit {:?}", one / rays.max(1));
        }
    }

    /// Снимок для глаз: cargo test sheet -- --ignored; NI_SHEET — куда положить BMP.
    #[test]
    #[ignore]
    fn sheet() {
        let (s, w, h) = (190.0f32, 250usize, 270usize);
        let mut all = vec![0xFF101014u32; w * 5 * h * 4];
        for i in 0..20usize {
            let mut p = Pose { skin: (i % 10) as i32, shadow: 1.0, ..pose(s) };
            p.cx = w as f32 * 0.5;
            p.cy = h as f32 * 0.62;
            if i >= 10 {
                p = Pose { hat: i as i32 - 9, prop: i as i32 - 9, yaw: 0.35, mouth_o: 0.6, tongue: 1.0, blush: 0.8, eye_l: (i % 10) as i32, eye_r: (i % 10) as i32, brow: 1.0, brow_l: 0.3, brow_r: 0.3, ..p };
            }
            p.tint = [0x7AB8FF, 0xFFB057, 0xC9B8FF, 0x8FA3C8, 0xFFC4DC, 0x8CE0A0, 0xFF8A3C, 0x66D17A, 0x4A6FA5, 0xA8E05F][i % 10];
            let mut px = vec![0u32; w * h];
            let bits: Vec<Bit> = (0..15).map(|k| Bit { kind: k, color: 0xFFC83A, x: (k % 5) as f32 * 0.5 - 1.0, y: 1.3 - (k / 5) as f32 * 0.3, z: 1.0, size: 0.1, rot: 0.0, alpha: 1.0 }).collect();
            let t = std::time::Instant::now();
            assert!(draw(&mut px, w, h, &p, if i == 0 { &bits } else { &[] }));
            let big = t.elapsed();
            let mut sm = vec![0u32; 56 * 60];
            let best = (0..30).map(|_| { let t = std::time::Instant::now(); draw(&mut sm, 56, 60, &Pose { scale: 16.5, cx: 28.0, cy: 36.0, ..p }, &[]); t.elapsed() }).min().unwrap();
            println!("{i}: {big:?}  small {best:?}");
            for y in 0..h {
                for x in 0..w {
                    let v = px[y * w + x];
                    let k = 255 - (v >> 24);
                    let d = &mut all[(i / 5 * h + y) * w * 5 + i % 5 * w + x];
                    let m = |s: u32| (v >> s & 255) + (*d >> s & 255) * k / 255;
                    *d = 0xFF << 24 | m(16) << 16 | m(8) << 8 | m(0);
                }
            }
        }
        let (bw, bh) = (w * 5, h * 4);
        let mut f: Vec<u8> = b"BM".to_vec();
        for v in [(54 + bw * bh * 4) as u32, 0, 54, 40, bw as u32, (-(bh as i32)) as u32, 1 | 32 << 16, 0, 0, 0, 0, 0, 0] { f.extend(v.to_le_bytes()); }
        for v in all { f.extend(v.to_le_bytes()); }
        std::fs::write(std::env::var("NI_SHEET").unwrap(), f).unwrap();
    }
}
