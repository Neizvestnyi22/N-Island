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
/// Гладкий шум 0…1 по решётке — без таблиц и синусов.
fn noise(p: V) -> f32 {
    let cell = |x: i32, y: i32, z: i32| {
        let mut h = (x.wrapping_mul(374_761_393) ^ y.wrapping_mul(668_265_263) ^ z.wrapping_mul(1_274_126_177)) as u32;
        h = (h ^ (h >> 13)).wrapping_mul(1_274_126_177);
        ((h ^ (h >> 16)) & 0xFFFF) as f32 / 65_535.0
    };
    let (x, y, z) = (p.0.floor(), p.1.floor(), p.2.floor());
    let f = |v: f32| v * v * (3.0 - 2.0 * v);
    let (u, v, w) = (f(p.0 - x), f(p.1 - y), f(p.2 - z));
    let (x, y, z) = (x as i32, y as i32, z as i32);
    let mix = |a: f32, b: f32, t: f32| a + (b - a) * t;
    let side = |z: i32| mix(mix(cell(x, y, z), cell(x + 1, y, z), u), mix(cell(x, y + 1, z), cell(x + 1, y + 1, z), u), v);
    mix(side(z), side(z + 1), w)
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
    /// Узор на шёрстке и его цвет; украшение на шее.
    pub pattern: i32, pub tint2: u32, pub neck: i32,
    /// Из чего сделан: 0 — мягкий на ощупь, 1 — глянец, 2 — плюш, 3 — жидкое стекло.
    pub mat: i32,
    /// Взмах крыльев: −1 — внизу, 1 — вверху.
    pub wing: f32,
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
    pub const FROG: i32 = 10;
    pub const BEAR: i32 = 11;
    pub const UNICORN: i32 = 12;
    pub const AXOLOTL: i32 = 13;
    pub const OWL: i32 = 14;
    pub const DOG: i32 = 15;
    pub const KOALA: i32 = 16;
    pub const SHEEP: i32 = 17;
    pub const DRAGON: i32 = 18;
    pub const OCTOPUS: i32 = 19;
    pub const HAMSTER: i32 = 20;
    pub const CAPYBARA: i32 = 21;
    pub const BEE: i32 = 22;
    pub const CHICK: i32 = 23;
    pub const RACCOON: i32 = 24;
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
    /// Лапа: на ней прорисованы пальцы.
    toes: bool,
    pos: V, ax: V, ay: V, az: V,
    a: V, round: f32,
    col: V, spec: f32, gloss: f32, emit: f32, metal: f32, stripe: V,
    // границы: центр в модели и его место в мире, радиус, круг на экране
    bc: V, br: f32, sx: f32, sy: f32, sr: f32, wc: V, wr: f32,
    // посчитанное заранее из размеров: деления, корни и синусы на каждом шаге луча не нужны
    k1: V, k2: V,
}

impl Part {
    fn new(kind: Kind, pos: V, a: V, col: V) -> Part {
        Part { kind, blend: 0.0, cast: false, body: false, toes: false, pos, ax: V(1.0, 0.0, 0.0), ay: V(0.0, 1.0, 0.0), az: V(0.0, 0.0, 1.0), a, round: 0.0,
            col, spec: 0.35, gloss: 40.0, emit: 0.0, metal: 0.0, stripe: col, bc: pos, br: 0.0, sx: 0.0, sy: 0.0, sr: 0.0, wc: V::default(), wr: 0.0, k1: V::default(), k2: V::default() }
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
        let one = V(1.0, 1.0, 1.0);
        match self.kind {
            Kind::Ell | Kind::Dome => (self.k1, self.k2) = (one.over(a), one.over(a * a)),
            Kind::Cone => {
                let b = ((a.0 - a.2) / a.1).clamp(-0.999, 0.999);
                let c = (1.0 - b * b).sqrt();
                self.k1 = V(b, c, c * a.1);
            }
            Kind::Ring => { let (s, c) = a.2.sin_cos(); self.k1 = V(s, c, 0.0); }
            _ => {}
        }
    }

    /// Расстояние до поверхности (чуть меньше настоящего — луч не перешагнёт).
    #[inline(always)]
    fn dist(&self, p: V, time: f32) -> f32 {
        let q = p - self.pos;
        let l = V(self.ax.dot(q), self.ay.dot(q), self.az.dot(q));
        let a = self.a;
        match self.kind {
            Kind::Ell => {
                let k0 = (l * self.k1).len();
                let k1 = (l * self.k2).len();
                if k1 < 1e-6 { -a.0.min(a.1).min(a.2) } else { k0 * (k0 - 1.0) / k1 }
            }
            Kind::Dome => {
                // купол зонта: верх эллипсоида, полый снизу
                let k0 = (l * self.k1).len();
                let k1 = (l * self.k2).len().max(1e-6);
                let d = k0 * (k0 - 1.0) / k1;
                (d.abs() - 0.02).max(-l.1) * 0.9
            }
            Kind::Cone => {
                let (r1, h, r2) = (a.0, a.1, a.2);
                let V(b, c, ch) = self.k1;
                let x = hyp(l.0, l.2);
                let k = -x * b + l.1 * c;
                if k < 0.0 { hyp(x, l.1) - r1 } else if k > ch { hyp(x, l.1 - h) - r2 } else { x * c + l.1 * b - r1 }
            }
            Kind::Box => {
                let d = V(l.0.abs() - a.0, l.1.abs() - a.1, l.2.abs() - a.2);
                V(d.0.max(0.0), d.1.max(0.0), d.2.max(0.0)).len() + d.0.max(d.1).max(d.2).min(0.0) - self.round
            }
            Kind::Ring => {
                let V(s, c, _) = self.k1;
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

impl Part {
    /// Куда смотрит поверхность тела у точки `p`. Эллипсоид и лапа — по формуле, остальное — по четырём точкам рядом.
    fn slope(&self, p: V, time: f32, h: f32) -> V {
        let q = p - self.pos;
        let l = V(self.ax.dot(q), self.ay.dot(q), self.az.dot(q));
        let l = match self.kind {
            Kind::Ell => l * self.k2,
            Kind::Cone => {
                let V(b, c, ch) = self.k1;
                let x = hyp(l.0, l.2);
                let k = -x * b + l.1 * c;
                if k < 0.0 { l } else if k > ch { V(l.0, l.1 - self.a.1, l.2) } else { let r = c / x.max(1e-6); V(l.0 * r, b, l.2 * r) }
            }
            _ => {
                let mut g = V::default();
                for e in [V(1.0, -1.0, -1.0), V(-1.0, -1.0, 1.0), V(-1.0, 1.0, -1.0), V(1.0, 1.0, 1.0)] { g += e * self.dist(p + e * h, time); }
                return g.norm();
            }
        };
        (self.ax * l.0 + self.ay * l.1 + self.az * l.2).norm()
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

struct Scene { parts: Vec<Part>, base: V, second: V, iris: V, r: [V; 3], t: V, s: V, smin: f32, px: f32, pose: Pose }

/// Тёмные носочки лисёнка.
const SOCK: V = V(0.075, 0.040, 0.035);
/// Мордочка овечки.
const WOOL_FACE: V = V(0.80, 0.62, 0.50);

/// Перепончатые крылья за спиной: три «пальца» и перепонка между ними.
fn wings(v: &mut Vec<Part>, p: &Pose, skin: V, bone: V) {
    for side in [-1.0f32, 1.0] {
        let root = V(side * 0.42, 0.18, -0.52);
        let f = p.wing * 0.50;
        let at = |x: f32, y: f32| root + turn(V(side * x, y, -0.06), 0.0, 0.0, side * f);
        let elbow = at(0.52, 0.50);
        v.push(Part::limb(root, elbow, 0.06, 0.045, bone).soft(0.03));
        for (x, y, r) in [(1.02f32, 0.42f32, 0.16f32), (0.92, 0.10, 0.15), (0.62, -0.10, 0.14)] {
            let tip = at(x, y);
            v.push(Part::limb(elbow, tip, 0.04, 0.02, bone).soft(0.03));
            let d = tip - elbow;
            v.push(Part::ell(elbow + d * 0.52, V(r, d.len() * 0.50, 0.025), skin).along(d).soft(0.05).shine(0.4, 30.0));
        }
    }
}

/// Пучок шерсти: три пряди веером из точки `at` в сторону `dir`.
fn tuft(v: &mut Vec<Part>, small: bool, at: V, dir: V, side: V, len: f32, col: V) {
    if small { return; }
    for k in [-1.0f32, 0.0, 1.0] {
        let d = (dir + side * (k * 0.55)).norm();
        v.push(Part::limb(at + side * (k * len * 0.18), at + d * (len * (1.0 - 0.18 * k.abs())), len * 0.30, 0.012, col).soft(0.05).shine(0.3, 26.0));
    }
}

/// Чубчик: три загнутые набок пряди, мягко растущие из макушки.
fn lock(v: &mut Vec<Part>, small: bool, at: V, wind: f32, size: f32, col: V) {
    // на маленьком персонаже хватает одной пряди потолще
    if small {
        v.push(Part::limb(at, at + V(0.16 + wind, 0.24, 0.10) * size, 0.13 * size, 0.03 * size, col).soft(0.07).shine(0.4, 30.0));
        return;
    }
    for (x, h, lean) in [(-0.07f32, 0.15f32, 0.05f32), (0.0, 0.22, 0.10), (0.08, 0.13, 0.13)] {
        let a = at + V(x, -0.03, 0.0) * size;
        let b = a + V(lean * 0.5 + wind * 0.5, h * 0.75, 0.05) * size;
        let c = b + V(lean + wind, h * 0.30, 0.05) * size;
        v.push(Part::limb(a, b, 0.105 * size, 0.070 * size, col).soft(0.07).shine(0.4, 30.0));
        v.push(Part::limb(b, c, 0.070 * size, 0.018 * size, col).soft(0.04).shine(0.4, 30.0));
    }
}

/// Точек на единицу модели, ниже которых персонаж считается маленьким (в свёрнутом островке).
const SMALL: f32 = 30.0;

/// Мелкие объёмные детали первых обликов: чубчики, щёчки, гребни, перья.
fn details(v: &mut Vec<Part>, p: &Pose, base: V, acc: V) {
    use skin::*;
    let bare = p.hat == 0;
    // мелочь меньше точки на маленьком персонаже не видна — её и не считаем
    let small = p.scale < SMALL;
    let (up, fwd) = (V(0.0, 1.0, 0.0), V(0.0, 0.0, 1.0));
    let pale = base.mix(WHITE, 0.72);
    let wind = (p.time * 2.0).sin() * 0.05 + p.tail * 0.05;
    match p.skin {
        BLOB if !small => for (i, side) in [-1.0f32, 1.0, 1.0].iter().enumerate() {
            // капли стекают по бокам и сливаются с телом
            let k = (p.time * 0.16 + i as f32 * 0.37).fract();
            let a = 0.62 - k * 1.05;
            v.push(Part { body: true, ..Part::ell(V(side * a.cos() * 0.75, a.sin() * 0.74, 0.16 + i as f32 * 0.14), V(0.085, 0.12, 0.085) * (k * PI).sin().max(0.05), base).soft(0.07).shine(0.7, 60.0) });
        },
        CAT => {
            if bare { lock(v, small, V(0.0, 0.69, 0.22), wind, 1.0, base); }
            for side in [-1.0f32, 1.0] { tuft(v, small, V(side * 0.66, -0.10, 0.34), V(side, -0.30, 0.0), up, 0.22, pale); }
        }
        FOX => {
            for side in [-1.0f32, 1.0] {
                tuft(v, small, V(side * 0.64, -0.16, 0.36), V(side, -0.42, 0.05), up, 0.32, WHITE);
                // чёрные кончики ушей
                let d = if side < 0.0 { p.ear_l } else { p.ear_r };
                let at = V(side * 0.47, 0.50, 0.02);
                let tip = at + turn(V(0.0, 0.61, 0.0), -d * 0.5, 0.0, -side * (0.26 + d * 0.95));
                v.push(Part::limb(at + (tip - at) * 0.72, tip + (tip - at) * 0.03, 0.105, 0.045, SOCK).soft(0.03).shine(0.35, 30.0));
            }
            if bare { lock(v, small, V(0.0, 0.69, 0.22), wind, 1.1, base); }
        }
        GHOST => {
            // завиток на макушке и лоскутки по краю, отстают от движения
            if bare {
                v.push(Part::limb(V(0.02, 0.66, 0.0), V(0.12 + wind, 0.92, 0.0), 0.17, 0.09, base).soft(0.14).shine(0.5, 40.0));
                v.push(Part::limb(V(0.12 + wind, 0.92, 0.0), V(0.27 + wind * 2.0, 0.90, 0.02), 0.09, 0.03, base).soft(0.06).shine(0.5, 40.0));
            }
            for side in [-1.0f32, 1.0] {
                let w = (p.time * 2.3 + side).sin() * 0.05;
                v.push(Part::limb(V(side * 0.56, -0.56, 0.0), V(side * (0.92 + w), -0.74 + w, -0.06), 0.17, 0.03, base).soft(0.14).shine(0.5, 40.0));
            }
        }
        ROBOT => {
            let iron = V(0.5, 0.52, 0.58);
            for side in [-1.0f32, 1.0] {
                let hand = if side < 0.0 { V(p.lx, p.ly, p.lz) } else { V(p.rx, p.ry, p.rz) };
                let sh = V(side * 0.70, -0.10, 0.12);
                // кольца-суставы и клешня из двух пальцев
                for k in [0.42f32, 0.70] { v.push(Part::cyl(sh + (hand - sh) * k, 0.145, 0.028, 0.02, iron).along(hand - sh).metal()); }
                let d = (hand - sh).norm();
                for e in [-1.0f32, 1.0] { v.push(Part::limb(hand + V(e * 0.05, 0.0, 0.03), hand + d * 0.17 + V(e * 0.085, 0.0, 0.03), 0.055, 0.035, iron).metal()); }
                // огоньки на «ушах»
                v.push(Part::ball(V(side * 0.90, 0.10, 0.0), 0.055, acc).glow(0.5 + 0.5 * p.glow.min(1.0)).shine(0.8, 60.0));
            }
            // решётка-плечики сверху
            if bare { for x in [-0.36f32, 0.36] { v.push(Part::cyl(V(x, 0.72, -0.05), 0.085, 0.035, 0.02, iron).metal()); } }
        }
        BUNNY => {
            if bare { lock(v, small, V(0.0, 0.68, 0.24), wind, 0.9, WHITE); }
            for side in [-1.0f32, 1.0] { tuft(v, small, V(side * 0.66, -0.14, 0.32), V(side, -0.25, 0.0), up, 0.18, WHITE); }
        }
        PANDA => {
            for side in [-1.0f32, 1.0] { v.push(Part::ell(V(side * 0.57, 0.60, 0.075), V(0.12, 0.12, 0.05), V(0.16, 0.13, 0.15)).soft(0.02)); }
            if bare {
                // веточка бамбука за ухом
                let green = lin(0x6CBF4B);
                let (a, b) = (V(0.40, 0.62, 0.30), V(0.66 + wind, 0.98, 0.26));
                v.push(Part::limb(a, b, 0.035, 0.028, green).shine(0.5, 40.0).cast());
                v.push(Part::ball(a + (b - a) * 0.55, 0.045, green * 0.8).soft(0.01));
                for (k, x, y) in [(0.55f32, -0.24f32, 0.12f32), (0.85, 0.24, 0.02), (1.0, -0.10, 0.22)] {
                    let s = a + (b - a) * k;
                    let d = V(x, y, 0.05);
                    v.push(Part::ell(s + d * 0.55, V(0.05, 0.15, 0.018), green.mix(lin(0xB9E769), 0.3)).along(d).shine(0.4, 36.0));
                }
            }
            for side in [-1.0f32, 1.0] { tuft(v, small, V(side * 0.68, -0.08, 0.30), V(side, -0.2, 0.0), up, 0.17, base); }
        }
        DINO => {
            // боковые гребешки, ноздри и клычки
            for side in [-1.0f32, 1.0] {
                for (a, l) in [(0.95f32, 1.24f32), (0.60, 1.22)] {
                    let c = V(side * a.cos() * 0.75, a.sin() * 0.76, -0.10);
                    if !bare && a > 0.8 { continue; }
                    v.push(Part::limb(c * 0.95, c * l, 0.10, 0.025, acc).soft(0.03).shine(0.5, 36.0));
                }
                v.push(Part::ball(V(side * 0.10 + p.look_x * 0.05, -0.02 + p.look_y * 0.03, 0.80), 0.032, base * 0.30).soft(0.03));
            }
            let sway = (p.time * 1.7).sin() * 0.12 + p.tail * 0.3;
            for k in [0.45f32, 0.75] {
                let c = V(0.3 + (0.82 + sway) * k, -0.5 - 0.12 * k, -0.48);
                v.push(Part::limb(c, c + V(0.05, 0.36 - 0.18 * k, 0.0), 0.09, 0.02, acc).soft(0.03).shine(0.5, 36.0));
            }
        }
        PENGUIN => {
            // золотые брови-пёрышки хохлатого пингвина
            let gold = lin(0xFFC83A);
            if bare {
                for side in [-1.0f32, 1.0] {
                    for i in 0..if small { 1 } else { 3 } {
                        let i = i as f32;
                        let a = V(side * (0.30 + i * 0.07), 0.60 - i * 0.05, 0.42 - i * 0.05);
                        // перо выгибается и опускается на конце
                        let b = a + V(side * (0.20 + i * 0.03), 0.10 - i * 0.05, -0.08);
                        v.push(Part::limb(a, b, 0.055, 0.052, gold).soft(0.04).shine(0.4, 36.0));
                        v.push(Part::limb(b, b + V(side * 0.15, -0.05 - i * 0.03 + wind, -0.05), 0.052, 0.020, gold).soft(0.04).shine(0.4, 36.0));
                    }
                }
                lock(v, small, V(0.0, 0.70, 0.10), wind, 0.9, base);
            }
            v.push(Part::limb(V(0.0, -0.52, -0.58), V(0.0, -0.66, -0.92), 0.17, 0.04, base).soft(0.10));
        }
        ALIEN => {
            // присоски на пальцах и ушные раковины
            for side in [-1.0f32, 1.0] {
                let hand = if side < 0.0 { V(p.lx, p.ly, p.lz) } else { V(p.rx, p.ry, p.rz) };
                if !small { for k in [-1.0f32, 0.0, 1.0] { v.push(Part::ball(hand + V(side * 0.10, k * 0.095, 0.05), 0.062, base.mix(WHITE, 0.25)).soft(0.05).shine(0.8, 60.0)); } }
                let d = if side < 0.0 { p.ear_l } else { p.ear_r };
                v.push(Part::limb(V(side * 0.68, 0.18, -0.02), V(side * 0.98, 0.34 - d * 0.3, -0.06), 0.13, 0.03, base).soft(0.08).shine(0.5, 40.0));
            }
        }
        FROG => {
            for side in [-1.0f32, 1.0] {
                // круглые пальцы на лапах
                let lift = if side < 0.0 { p.foot_l } else { p.foot_r };
                for k in [-1.0f32, 0.0, 1.0] { v.push(Part::ball(V(side * 0.36 + k * 0.17, -0.76 + lift, 0.46 + lift * 0.3), 0.078, base * 0.80).soft(0.04).shine(0.6, 50.0)); }
            }
            if bare {
                // кувшинка на макушке
                let o = V(0.0, 0.79 + p.hat_y, 0.20);
                v.push(Part::ell(o, V(0.26, 0.030, 0.22), lin(0x3E9B4A)).shine(0.5, 40.0).cast());
                for i in 0..6 {
                    let a = i as f32 / 6.0 * PI * 2.0;
                    let d = V(a.sin() * 0.75, 0.75, a.cos() * 0.75).norm();
                    v.push(Part::ell(o + d * 0.15, V(0.075, 0.16, 0.038), lin(0xFF9CC4)).along(d).soft(0.01).shine(0.4, 36.0));
                }
                v.push(Part::ball(o + up * 0.10, 0.075, GOLD).shine(0.6, 40.0));
            }
        }
        BEAR => {
            if bare { lock(v, small, V(0.0, 0.69, 0.18), wind, 1.0, base); }
            for side in [-1.0f32, 1.0] { tuft(v, small, V(side * 0.68, -0.08, 0.30), V(side, -0.25, 0.0), up, 0.19, base); }
        }
        UNICORN => {
            // локоны чёлки и копытца
            if bare {
                for (i, c) in [0xFF6B9Bu32, 0xFFB340, 0xB08CFF].iter().enumerate() {
                    let i = i as f32;
                    let a = V(0.10 + i * 0.12, 0.74 - i * 0.05, 0.28 - i * 0.05);
                    v.push(Part::limb(a, a + V(0.16 + wind, -0.17 - i * 0.03, 0.20 - i * 0.05), 0.095, 0.03, lin(*c)).soft(0.03).shine(0.5, 36.0));
                }
            }
            for side in [-1.0f32, 1.0] {
                let d = if side < 0.0 { p.ear_l } else { p.ear_r };
                let at = V(side * 0.46, 0.58, 0.11) + turn(V(0.0, 0.10, 0.0), -d * 0.4, 0.0, -side * (0.30 + d * 0.9));
                v.push(Part::limb(at, at + turn(V(0.0, 0.14, 0.0), -d * 0.4, 0.0, -side * (0.30 + d * 0.9)), 0.075, 0.02, V(0.95, 0.45, 0.62)).soft(0.02));
            }
        }
        AXOLOTL => {
            // бахрома на жабрах и гребешок
            let gill = lin(0xFF3B6B);
            for side in [-1.0f32, 1.0] {
                let droop = if side < 0.0 { p.ear_l } else { p.ear_r };
                for i in 0..3 {
                    let a = 0.75 - i as f32 * 0.55 - droop * 0.35 + (p.time * 1.7 + i as f32 * 0.8).sin() * 0.06;
                    let from = V(side * 0.70, 0.30 - i as f32 * 0.17, -0.05);
                    let d = V(side * a.cos(), a.sin(), -0.1);
                    let n = V(-d.1, d.0, 0.0);
                    if small { continue; }
                    for (k, e) in [(0.26f32, 1.0f32), (0.34, -1.0)] {
                        let c = from + d * k;
                        v.push(Part::limb(c, c + d * 0.09 + n * (e * 0.12), 0.036, 0.015, gill).soft(0.03).shine(0.5, 36.0));
                    }
                }
            }
            if bare { v.push(Part::ell(V(0.0, 0.72, -0.16), V(0.035, 0.18, 0.36), base.mix(WHITE, 0.35)).soft(0.08).shine(0.5, 40.0)); }
        }
        OWL => {
            // пёстрые «брови» и хвост веером
            for side in [-1.0f32, 1.0] {
                v.push(Part::limb(V(side * 0.07, 0.36, 0.72), V(side * 0.52, 0.66, 0.34), 0.055, 0.035, base * 0.55).soft(0.05).shine(0.3, 26.0));
                for k in 0..if small { 0 } else { 3 } {
                    let k = k as f32;
                    let hand = if side < 0.0 { V(p.lx, p.ly, p.lz) } else { V(p.rx, p.ry, p.rz) };
                    let sh = V(side * 0.70, -0.10, 0.12);
                    let c = sh + (hand - sh) * (0.55 + k * 0.22);
                    v.push(Part::ell(c + fwd * 0.13, V(0.085 - k * 0.012, 0.12, 0.05), base * (0.78 - k * 0.12)).along(sh - hand).soft(0.02).shine(0.3, 26.0));
                }
                v.push(Part::limb(V(side * 0.12, -0.52, -0.58), V(side * 0.22, -0.72, -0.94), 0.13, 0.06, base * 0.6).soft(0.05));
            }
        }
        _ => {}
    }
}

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
        UNICORN | SHEEP => WHITE.mix(tint, 0.22),
        _ => tint,
    };
    let foot_col = match sk { PANDA => BLACK, FOX => SOCK, CAT | BUNNY => base.mix(WHITE, 0.72), ROBOT => V(0.28, 0.3, 0.36), PENGUIN | CHICK => V(0.95, 0.38, 0.04), RACCOON => base * 0.22, SHEEP => V(0.10, 0.085, 0.09), BEE => V(0.045, 0.035, 0.03), OWL => V(0.95, 0.45, 0.08), UNICORN => tint * 0.8, _ => base * 0.72 };
    let limb_col = match sk { PANDA => BLACK, RACCOON => base * 0.30, SHEEP => V(0.10, 0.085, 0.09), BEE => V(0.045, 0.035, 0.03), ROBOT => V(0.28, 0.3, 0.36), _ => base };
    let mut v: Vec<Part> = Vec::with_capacity(40);
    let body_spec = if sk == ROBOT { 0.9 } else { 0.55 };

    // --- тело и то, что с ним слито
    let torso = match sk {
        ROBOT => Part::cube(V(0.0, 0.0, 0.0), V(0.60, 0.50, 0.42), 0.22, base),
        GHOST => Part::new(Kind::Ghost, V(0.0, 0.0, 0.0), V(1.0, 1.0, 1.0), base),
        _ => Part::ell(V(0.0, 0.0, 0.0), V(0.86, if sk == PENGUIN { 0.84 } else { 0.77 }, 0.74), base),
    };
    v.push(Part { body: true, ..torso.soft(0.12).shine(body_spec, 46.0) });
    // фигурка, а не шар: пухлый низ, у зверей — щёки и мордочка, выступающая вперёд
    if !matches!(sk, ROBOT | GHOST) {
        v.push(Part { body: true, ..Part::ell(V(0.0, -0.27, 0.02), V(0.88, 0.50, 0.76), base).soft(0.16).shine(body_spec, 46.0) });
        let snout = match sk {
            CAT => Some((V(0.0, -0.17, 0.62), V(0.27, 0.17, 0.20))),
            FOX => Some((V(0.0, -0.15, 0.62), V(0.24, 0.17, 0.30))),
            BEAR => Some((V(0.0, -0.17, 0.60), V(0.28, 0.20, 0.25))),
            BUNNY => Some((V(0.0, -0.16, 0.62), V(0.25, 0.16, 0.19))),
            PANDA => Some((V(0.0, -0.17, 0.60), V(0.27, 0.18, 0.21))),
            DINO => Some((V(0.0, -0.17, 0.58), V(0.38, 0.20, 0.25))),
            UNICORN => Some((V(0.0, -0.20, 0.60), V(0.31, 0.21, 0.24))),
            DOG => Some((V(0.0, -0.15, 0.62), V(0.27, 0.19, 0.29))),
            KOALA => Some((V(0.0, -0.18, 0.58), V(0.26, 0.17, 0.20))),
            HAMSTER => Some((V(0.0, -0.16, 0.62), V(0.21, 0.14, 0.18))),
            CAPYBARA => Some((V(0.0, -0.13, 0.58), V(0.36, 0.25, 0.33))),
            RACCOON => Some((V(0.0, -0.15, 0.62), V(0.24, 0.16, 0.27))),
            DRAGON => Some((V(0.0, -0.16, 0.58), V(0.34, 0.20, 0.28))),
            SHEEP => Some((V(0.0, -0.06, 0.50), V(0.46, 0.42, 0.32))),
            _ => None,
        };
        if let Some((o, r)) = snout { v.push(Part { body: true, ..Part::ell(o, r, base).soft(0.16).shine(body_spec, 46.0) }); }
    }

    for side in [-1.0f32, 1.0] {
        let hand = if side < 0.0 { V(p.lx, p.ly, p.lz) } else { V(p.rx, p.ry, p.rz) };
        let shoulder = V(side * 0.70, -0.10, 0.12);
        if matches!(sk, PENGUIN | OWL | CHICK) {
            let d = hand - shoulder;
            v.push(Part::ell(shoulder + d * 0.55, V(0.13, 0.30, 0.20), base).along(-d).soft(0.08).shine(0.5, 40.0));
        } else {
            let paw = matches!(sk, CAT | BUNNY | PANDA | FOX | BEAR | DOG | KOALA | HAMSTER | RACCOON);
            v.push(Part { toes: paw, ..Part::limb(shoulder, hand, 0.115, 0.145, limb_col).soft(if sk == ROBOT { 0.02 } else { 0.10 }).shine(0.5, 40.0).cast() });
        }
        if !matches!(sk, GHOST | OCTOPUS) {
            let lift = if side < 0.0 { p.foot_l } else { p.foot_r };
            let r = match sk { PENGUIN | CHICK => V(0.23, 0.08, 0.29), OWL => V(0.19, 0.10, 0.27), FROG => V(0.29, 0.10, 0.32), BUNNY => V(0.21, 0.13, 0.34), _ => V(0.21, 0.135, 0.27) };
            let soft = if matches!(sk, PENGUIN | ROBOT | PANDA | OWL | UNICORN | CHICK | RACCOON | SHEEP | BEE) { 0.02 } else { 0.09 };
            v.push(Part { toes: sk != ROBOT, ..Part::ell(V(side * 0.36, -0.73 + lift, 0.20 + lift * 0.3), r, foot_col).soft(soft).shine(0.45, 36.0) });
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
        FROG => {
            // глаза-бугры на макушке: лицо рисуется и на них
            for side in [-1.0f32, 1.0] {
                v.push(Part { body: true, ..Part::ball(V(side * FROG_X, 0.60, 0.26), 0.27, base).soft(0.12).shine(body_spec, 46.0) });
            }
        }
        BEAR => {
            for (side, droop) in ears {
                let o = V(side * (0.54 + droop * 0.06), 0.60 - droop * 0.14, -0.02);
                v.push(Part::ell(o, V(0.23, 0.23, 0.14), base).soft(0.05).shine(0.35, 30.0));
                v.push(Part::ell(o + V(0.0, -0.01, 0.10), V(0.13, 0.13, 0.07), base.mix(WHITE, 0.45)).soft(0.015).shine(0.15, 20.0));
            }
            v.push(Part::ball(V(0.0, -0.46, -0.72), 0.16, base).soft(0.06));
        }
        UNICORN => {
            let rainbow = [0xFF6B9B, 0xFFB340, 0xFFE27A, 0x6BE39A, 0x6BC4FF, 0xB08CFF];
            for (side, droop) in ears {
                let at = V(side * 0.46, 0.56, 0.02);
                let tip = at + turn(V(0.0, 0.34, 0.0), -droop * 0.4, 0.0, -side * (0.30 + droop * 0.9));
                v.push(Part::limb(at, tip, 0.15, 0.04, base).soft(0.06).shine(0.4, 36.0));
            }
            if p.hat == 0 {
                v.push(Part::limb(V(0.0, 0.70, 0.26), V(0.0, 1.22, 0.46), 0.115, 0.02, GOLD).stripes(V(1.0, 0.85, 0.45)).shine(1.0, 60.0).cast());
            }
            // грива — от чёлки к спине, хвост — тех же цветов
            let w = (p.time * 1.6).sin() * 0.03 + p.tail * 0.06;
            for (i, c) in rainbow.iter().enumerate() {
                let a = -0.28 + i as f32 * 0.44;
                if i < 2 && p.hat != 0 { continue; }
                v.push(Part::ball(V(0.14 * (1.0 - i as f32 * 0.1) + w, 0.80 * a.cos(), -0.78 * a.sin()), 0.20, lin(*c)).soft(0.04).shine(0.4, 30.0));
            }
            let sway = (p.time * 1.8).sin() * 0.12 + p.tail * 0.3;
            for (i, c) in [0xFF6B9B, 0x6BE39A, 0xB08CFF].iter().enumerate() {
                let y = i as f32 * 0.13;
                v.push(Part::limb(V(0.46, -0.36 - y * 0.4, -0.44), V(1.04 + sway - y * 0.3, -0.18 - y, -0.40), 0.10, 0.07, lin(*c)).soft(0.05).shine(0.4, 30.0));
            }
        }
        AXOLOTL => {
            // по три «пёрышка» жабр с каждой стороны
            let gill = base.mix(lin(0xFF3B6B), 0.62) * 0.9;
            for (side, droop) in ears {
                for i in 0..3 {
                    let a = 0.75 - i as f32 * 0.55 - droop * 0.35 + (p.time * 1.7 + i as f32 * 0.8).sin() * 0.06;
                    let from = V(side * 0.70, 0.30 - i as f32 * 0.17, -0.05);
                    v.push(Part::limb(from, from + V(side * a.cos() * 0.42, a.sin() * 0.42, -0.04), 0.085, 0.05, gill).soft(0.05).shine(0.45, 36.0));
                }
            }
            let sway = (p.time * 1.5).sin() * 0.14 + p.tail * 0.3;
            v.push(Part::limb(V(0.3, -0.5, -0.45), V(1.08 + sway, -0.50, -0.5), 0.22, 0.06, base).soft(0.2).shine(0.5, 40.0));
        }
        OWL => {
            for (side, droop) in ears {
                let at = V(side * 0.46, 0.58, 0.06);
                v.push(Part::limb(at, at + turn(V(0.0, 0.32, 0.0), 0.0, 0.0, -side * (0.55 + droop * 0.8)), 0.16, 0.03, base * 0.75).soft(0.10).shine(0.35, 30.0));
            }
        }
        DOG => {
            // уши мягко свисают и подпрыгивают на бегу
            for (side, droop) in ears {
                let at = V(side * 0.50, 0.52, 0.04);
                let mid = at + turn(V(0.0, 0.20, 0.04), 0.0, 0.0, -side * (0.95 - droop * 0.7));
                let tip = mid + turn(V(0.0, -0.36, 0.08), 0.0, 0.0, side * (0.30 + droop * 1.1));
                v.push(Part::limb(at, mid, 0.17, 0.15, base * 0.62).soft(0.08).shine(0.35, 30.0));
                v.push(Part::limb(mid, tip, 0.15, 0.12, base * 0.50).soft(0.06).shine(0.35, 30.0));
            }
            let wag = (p.time * 9.0).sin() * 0.10 * (0.4 + p.tail.abs()) + p.tail * 0.3;
            v.push(Part::limb(V(0.34, -0.42, -0.52), V(0.86 + wag, 0.02, -0.56), 0.14, 0.09, base).soft(0.10).shine(0.35, 30.0));
            v.push(Part::ball(V(0.90 + wag, 0.08, -0.56), 0.11, WHITE).soft(0.08).shine(0.3, 30.0));
        }
        KOALA => {
            for (side, droop) in ears {
                let o = V(side * (0.72 + droop * 0.05), 0.48 - droop * 0.14, -0.02);
                v.push(Part::ell(o, V(0.31, 0.29, 0.15), base).soft(0.06).shine(0.3, 26.0));
                v.push(Part::ell(o + V(side * 0.01, -0.03, 0.10), V(0.19, 0.17, 0.08), base.mix(WHITE, 0.68)).soft(0.05).shine(0.2, 20.0));
                // пушистые кончики
                for k in 0..if p.scale < SMALL { 0 } else { 3 } {
                    let a = 0.15 + k as f32 * 0.55;
                    let d = V(side * a.cos(), a.sin() - 0.25, 0.0);
                    v.push(Part::limb(o + d * 0.20, o + d * 0.37, 0.07, 0.02, base.mix(WHITE, 0.25)).soft(0.07));
                }
            }
        }
        SHEEP => {
            // шубка из завитков вокруг мордочки
            for i in 0..9 {
                let a = 0.10 + i as f32 / 8.0 * (PI - 0.20);
                let b = (p.time * 1.3 + i as f32).sin() * 0.008;
                v.push(Part::ball(V(a.cos() * 0.70, a.sin() * 0.66 + 0.08 + b, 0.16), 0.23, base).soft(0.05).shine(0.2, 20.0));
            }
            for (x, y, z) in [(-0.62f32, -0.30f32, 0.30f32), (0.62, -0.30, 0.30), (-0.34, 0.55, 0.42), (0.34, 0.55, 0.42), (0.0, 0.62, 0.46)] {
                if p.hat != 0 && y > 0.5 { continue; }
                v.push(Part::ball(V(x, y, z), 0.21, base).soft(0.05).shine(0.2, 20.0));
            }
            for (side, droop) in ears {
                let at = V(side * 0.66, 0.24, 0.32);
                let d = turn(V(side, 0.0, 0.0), 0.0, 0.0, -side * (0.35 + droop * 0.9));
                v.push(Part::ell(at + d * 0.20, V(0.10, 0.25, 0.07), WOOL_FACE).along(d).soft(0.03).shine(0.35, 30.0));
            }
        }
        DRAGON => {
            for (side, droop) in ears {
                if p.hat == 0 {
                    let at = V(side * 0.34, 0.62, 0.06);
                    v.push(Part::limb(at, at + V(side * 0.16, 0.24, -0.04), 0.095, 0.06, GOLD).soft(0.02).shine(0.8, 50.0));
                    v.push(Part::limb(at + V(side * 0.16, 0.24, -0.04), at + V(side * 0.12, 0.44, -0.02), 0.06, 0.015, GOLD).soft(0.03).shine(0.8, 50.0));
                }
                let e = V(side * 0.68, 0.36, 0.0);
                v.push(Part::limb(e, e + turn(V(side * 0.32, 0.12, -0.04), 0.0, 0.0, -side * droop * 0.8), 0.10, 0.02, acc).soft(0.05).shine(0.4, 36.0));
            }
            wings(&mut v, p, acc, base * 0.8);
            for i in 1..5 {
                let a = -0.05 + i as f32 * 0.42;
                let c = V(0.0, 0.76 * a.cos(), -0.73 * a.sin());
                v.push(Part::limb(c * 0.94, c * (1.26 - i as f32 * 0.02), 0.11, 0.02, acc).soft(0.03).shine(0.5, 36.0));
            }
            let sway = (p.time * 1.7).sin() * 0.12 + p.tail * 0.3;
            let (a, b) = (V(0.96 + sway, -0.55, -0.5), V(1.16 + sway, -0.28, -0.46));
            v.push(Part::limb(V(0.3, -0.5, -0.45), a, 0.24, 0.09, base).soft(0.2).shine(0.5, 40.0));
            v.push(Part::limb(a, b, 0.09, 0.05, base).soft(0.10).shine(0.5, 40.0));
            v.push(Part::limb(b, b + V(0.05, 0.22, 0.0), 0.12, 0.01, acc).soft(0.04).shine(0.5, 40.0));
        }
        OCTOPUS => {
            // шесть щупалец по кругу: каждое изгибается со своей задержкой
            for i in 0..6 {
                let a = -0.52 + i as f32 / 5.0 * (PI + 1.04);
                let w = (p.time * 1.9 + i as f32 * 1.3).sin();
                let lift = if i < 3 { p.foot_r } else { p.foot_l };
                let from = V(a.cos() * 0.46, -0.52, a.sin() * 0.34);
                let mid = V(a.cos() * (0.80 + w * 0.03), -0.76 + lift * 0.6, a.sin() * 0.56);
                let tip = mid + V(a.cos() * 0.22, 0.13 + w * 0.05 + lift * 0.4, a.sin() * 0.16);
                v.push(Part::limb(from, mid, 0.20, 0.12, base).soft(0.12).shine(body_spec, 46.0));
                v.push(Part::limb(mid, tip, 0.12, 0.06, base).soft(0.08).shine(body_spec, 46.0));
            }
        }
        HAMSTER => {
            for (side, droop) in ears {
                let o = V(side * (0.50 + droop * 0.05), 0.60 - droop * 0.12, 0.0);
                v.push(Part::ell(o, V(0.19, 0.19, 0.10), base * 0.85).soft(0.04).shine(0.3, 26.0));
                v.push(Part::ell(o + V(0.0, -0.01, 0.075), V(0.11, 0.11, 0.05), pink.mix(base, 0.25)).soft(0.015).shine(0.15, 20.0));
                // защёчные мешки
                v.push(Part { body: true, ..Part::ball(V(side * 0.46, -0.19, 0.40), 0.31, base).soft(0.14).shine(0.4, 36.0) });
            }
            v.push(Part::ball(V(0.0, -0.52, -0.74), 0.09, pink.mix(base, 0.4)).soft(0.05));
        }
        CAPYBARA => {
            for (side, droop) in ears {
                let o = V(side * (0.52 + droop * 0.04), 0.58 - droop * 0.12, -0.04);
                v.push(Part::ell(o, V(0.13, 0.15, 0.09), base * 0.72).soft(0.04).shine(0.3, 26.0));
                v.push(Part::ell(o + V(0.0, -0.01, 0.06), V(0.07, 0.085, 0.045), base * 0.35).soft(0.015));
            }
            if p.hat == 0 {
                // мандарин на голове — куда же без него
                let w = p.roll * -0.10;
                v.push(Part::ell(V(w, 0.92 + p.hat_y, 0.06), V(0.185, 0.165, 0.185), lin(0xFF9A1F)).shine(0.45, 26.0).cast());
                v.push(Part::limb(V(w, 1.07 + p.hat_y, 0.06), V(w + 0.02, 1.13 + p.hat_y, 0.06), 0.022, 0.018, lin(0x5A7D2A)));
                v.push(Part::ell(V(w + 0.11, 1.12 + p.hat_y, 0.08), V(0.10, 0.025, 0.055), lin(0x5DBB45)).rot(0.0, 0.0, 0.35).shine(0.5, 40.0));
            }
        }
        BEE => {
            for side in [-1.0f32, 1.0] {
                let w = (p.time * 2.4 + side).sin() * 0.05;
                let (a, b) = (V(side * 0.22, 0.66, 0.16), V(side * 0.36 + w, 1.02, 0.26));
                v.push(Part::limb(a, b, 0.04, 0.03, DARK).soft(0.03));
                v.push(Part::ball(b + V(0.0, 0.04, 0.02), 0.075, DARK).soft(0.02).shine(0.9, 60.0));
                // пара крыльев дрожит, пока пчела не спит
                let f = p.wing * 0.55;
                for (big, up, back) in [(1.0f32, 0.62f32, -0.40f32), (0.68, 0.10, -0.46)] {
                    let d = turn(V(side * 0.86, up, -0.10), 0.0, 0.0, side * f).norm();
                    v.push(Part::ell(V(side * 0.44, 0.22, back) + d * (0.42 * big), V(0.24 * big, 0.44 * big, 0.035), V(0.72, 0.88, 1.0)).along(d).shine(1.0, 90.0));
                }
            }
            v.push(Part::limb(V(0.0, -0.36, -0.70), V(0.0, -0.44, -0.98), 0.10, 0.01, DARK).soft(0.03).shine(0.8, 50.0));
        }
        CHICK => {
            if p.hat == 0 {
                for (x, h) in [(-0.12f32, 0.17f32), (0.0, 0.26), (0.12, 0.17)] {
                    let w = (p.time * 2.2 + x * 9.0).sin() * 0.03 + p.tail * 0.05;
                    v.push(Part::limb(V(x * 0.6, 0.72, 0.04), V(x * 1.7 + w, 0.80 + h, 0.02), 0.07, 0.025, base).soft(0.06));
                }
            }
            v.push(Part::limb(V(0.0, -0.32, -0.62), V(0.0, -0.10 + p.tail * 0.04, -0.98), 0.20, 0.05, base).soft(0.12));
        }
        RACCOON => {
            for (side, droop) in ears {
                let o = V(side * (0.52 + droop * 0.05), 0.58 - droop * 0.12, -0.02);
                v.push(Part::limb(o - V(side * 0.03, 0.06, 0.0), o + V(side * 0.07, 0.17, 0.0), 0.18, 0.08, base * 0.55).soft(0.05).shine(0.3, 26.0));
                v.push(Part::ell(o + V(side * 0.02, 0.03, 0.12), V(0.09, 0.11, 0.05), WHITE).soft(0.02));
            }
            // полосатый хвост: кольца разного цвета сливаются по краям
            let sway = (p.time * 1.8).sin() * 0.12 + p.tail * 0.3;
            let at = |k: f32| V(0.40 + k * 0.62 + sway * k, -0.50 + k * k * 0.72, -0.44);
            for i in 0..6 {
                let (a, b) = (i as f32 / 6.0, (i + 1) as f32 / 6.0);
                let r = |k: f32| 0.13 + 0.10 * (k * PI).sin();
                v.push(Part::limb(at(a), at(b), r(a), r(b) * if i == 5 { 0.5 } else { 1.0 }, if i % 2 == 0 { base } else { base * 0.16 }).soft(0.025).shine(0.3, 26.0));
            }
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
    details(&mut v, p, base, acc);
    // носики и клюв
    let nose = |y: f32, z: f32| V(p.look_x * 0.05, y + p.look_y * 0.03, z);
    match sk {
        CAT => v.push(Part::ell(nose(-0.075, 0.805), V(0.062, 0.044, 0.045), V(0.80, 0.20, 0.26)).shine(0.9, 60.0)),
        BUNNY => v.push(Part::ell(nose(-0.075, 0.795), V(0.055, 0.042, 0.04), V(0.85, 0.25, 0.32)).shine(0.8, 60.0)),
        PANDA | FOX | BEAR => v.push(Part::ell(nose(-0.085, match sk { FOX => 0.915, BEAR => 0.845, _ => 0.805 }), V(0.085, 0.058, 0.055), DARK).shine(1.0, 70.0)),
        DOG | RACCOON => v.push(Part::ell(nose(-0.075, 0.885), V(0.095, 0.066, 0.06), DARK).shine(1.0, 70.0)),
        KOALA => v.push(Part::ell(nose(-0.06, 0.76), V(0.115, 0.165, 0.075), V(0.05, 0.045, 0.055)).shine(0.7, 40.0)),
        HAMSTER => v.push(Part::ell(nose(-0.075, 0.795), V(0.052, 0.038, 0.04), V(0.85, 0.25, 0.32)).shine(0.8, 60.0)),
        CAPYBARA => v.push(Part::ell(nose(0.02, 0.855), V(0.15, 0.075, 0.06), base * 0.22).soft(0.03).shine(0.5, 36.0)),
        SHEEP => v.push(Part::ell(nose(-0.09, 0.825), V(0.065, 0.040, 0.035), V(0.50, 0.24, 0.28)).shine(0.5, 40.0)),
        DRAGON => for side in [-1.0f32, 1.0] { v.push(Part::ball(nose(-0.03, 0.80) + V(side * 0.10, 0.0, 0.0), 0.035, base * 0.25).soft(0.03)); },
        CHICK => v.push(Part::limb(nose(-0.06, 0.70), nose(-0.09, 0.88), 0.085, 0.025, V(0.98, 0.42, 0.04)).shine(0.6, 50.0)),
        PENGUIN => v.push(Part::ell(nose(-0.11, 0.75), V(0.12, 0.06, 0.15), V(0.95, 0.40, 0.04)).shine(0.6, 50.0)),
        OWL => v.push(Part::limb(nose(-0.01, 0.74), nose(-0.15, 0.84), 0.075, 0.03, V(0.95, 0.45, 0.06)).shine(0.6, 50.0)),
        _ => {}
    }
    if p.scarf > 0.01 {
        let c = lin(0xD83A3A);
        v.push(Part::ring(V(0.0, -0.44, 0.0), 0.70, 0.115, PI, c).rot(PI / 2.0, 0.0, 0.0).stripes(WHITE).shine(0.1, 12.0));
        v.push(Part::limb(V(0.34, -0.46, 0.64), V(0.42, -0.80, 0.70), 0.10, 0.12, c).stripes(WHITE).shine(0.1, 12.0));
    }
    neck(&mut v, p, acc);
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
        q.wr = (q.br * big + q.blend * 0.35) * 1.02 + 0.005;
        q.sr = (q.br * big + q.blend * 0.35) * f * 1.04 + 0.01;
    }
    let second = lin(p.tint2);
    if matches!(p.pattern, 4..=6) {
        // переливы идут по всему телу: уши, лапы и хвост — того же оттенка, что бок рядом с ними
        for q in v.iter_mut().filter(|q| !q.body && q.col == base && q.stripe == q.col) { q.col = wash(p.pattern, q.bc, base, second); q.stripe = q.col; }
    }
    let iris = lin(match sk {
        CAT => 0x58D66B, FOX => 0xFFB02E, DINO | FROG => 0xFFC93C, PENGUIN => 0x5AC8FF, ALIEN | GHOST => 0xA58BFF,
        BUNNY | AXOLOTL => 0xE0567E, PANDA | BEAR => 0xC07A45, UNICORN => 0xC77DFF, OWL => 0xFFB52E,
        DOG | HAMSTER | CAPYBARA => 0x9A5B2E, KOALA => 0xB07A3C, SHEEP => 0x7FB3E8, DRAGON => 0xFFC21F, OCTOPUS => 0x4FD8D0, BEE | CHICK => 0x7A4A1E, RACCOON => 0x5FC47A, _ => 0x3FA0FF,
    });
    Scene { parts: v, base, second, iris, r, t, s, smin: s.0.min(s.1), px: 1.0 / p.scale, pose: *p }
}

fn hat(v: &mut Vec<Part>, p: &Pose, acc: V) {
    let y = 0.66 + p.hat_y + match p.skin { skin::ROBOT => 0.05, skin::PENGUIN => 0.08, skin::FROG => 0.13, _ => 0.0 };
    // у лягушонка спереди глаза — шапка сидит за ними
    let back = if p.skin == skin::FROG && !matches!(p.hat, 3 | 7) { -0.26 } else { 0.0 };
    let at = |x: f32, dy: f32, z: f32| V(x, y + dy, z + back);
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
        14 => {
            // шлем викинга с рогами
            v.push(Part::ell(at(0.0, -0.12, -0.02), V(0.62, 0.46, 0.60), STEEL).metal().cast());
            v.push(flat(Part::ring(at(0.0, 0.0, -0.02), 0.57, 0.06, PI, GOLD)).metal());
            for s in [-1.0f32, 1.0] {
                let a = at(s * 0.52, 0.10, 0.0);
                let b = a + V(s * 0.30, 0.10, 0.04);
                v.push(Part::limb(a, b, 0.12, 0.095, V(0.92, 0.84, 0.66)).shine(0.6, 40.0));
                v.push(Part::limb(b, b + V(s * 0.06, 0.34, 0.04), 0.095, 0.02, V(0.92, 0.84, 0.66)).shine(0.6, 40.0));
            }
        }
        15 => {
            // ковбойская шляпа
            let c = lin(0x9A5B2E);
            v.push(Part::ell(at(0.0, 0.05, 0.0), V(0.84, 0.05, 0.60), c).shine(0.2, 18.0).cast());
            for s in [-1.0f32, 1.0] {
                v.push(Part::limb(at(s * 0.74, 0.10, -0.22), at(s * 0.74, 0.10, 0.22), 0.07, 0.07, c).soft(0.02).shine(0.2, 18.0));
                v.push(Part::limb(at(s * 0.10, 0.12, 0.0), at(s * 0.12, 0.40, 0.0), 0.30, 0.15, c).shine(0.2, 18.0));
            }
            v.push(flat(Part::ring(at(0.0, 0.11, 0.0), 0.38, 0.045, PI, lin(0x3A2012))).shine(0.4, 30.0));
        }
        16 => {
            // цилиндр
            let c = V(0.025, 0.025, 0.035);
            v.push(Part::cyl(at(0.0, 0.05, 0.0), 0.60, 0.01, 0.03, c).shine(0.8, 50.0).cast());
            v.push(Part::cyl(at(0.0, 0.36, 0.0), 0.36, 0.28, 0.03, c).shine(0.8, 50.0));
            v.push(Part::cyl(at(0.0, 0.16, 0.0), 0.372, 0.05, 0.03, acc).shine(0.5, 36.0));
        }
        17 => {
            // вязаная шапка с помпоном
            let c = acc.mix(lin(0x3C64C8), 0.35);
            v.push(Part::ell(at(0.0, -0.06, -0.02), V(0.62, 0.50, 0.60), c).stripes(c.mix(WHITE, 0.35)).shine(0.05, 8.0).cast());
            v.push(flat(Part::ring(at(0.0, 0.02, -0.02), 0.54, 0.10, PI, WHITE.mix(c, 0.12))).shine(0.05, 8.0));
            v.push(Part::ball(at(sway * 0.4, 0.50, 0.0), 0.16, WHITE).shine(0.05, 8.0));
        }
        18 => {
            // росток
            let c = lin(0x4CC25A);
            let top = at(sway * 0.8, 0.40, 0.0);
            v.push(Part::limb(at(0.0, 0.04, 0.0), top, 0.04, 0.03, c * 0.8).shine(0.4, 30.0));
            for s in [-1.0f32, 1.0] {
                v.push(Part::ell(top + V(s * 0.20, 0.07, 0.02), V(0.21, 0.035, 0.11), c).rot(0.35, 0.0, s * (0.42 + sway)).shine(0.5, 36.0).cast());
            }
        }
        _ => {}
    }
}

/// Украшение на шее.
fn neck(v: &mut Vec<Part>, p: &Pose, acc: V) {
    let flat = |q: Part| q.rot(PI / 2.0, 0.0, 0.0);
    if p.neck == 4 {
        // плащ за спиной, развевается
        let w = (p.time * 2.2).sin() * 0.05 + p.tail * 0.12;
        for i in 0..7 {
            let k = (i as f32 - 3.0) / 3.0;
            let wave = (p.time * 2.2 + i as f32 * 0.9).sin() * 0.05;
            let (a, b) = (k * 1.05, k * 0.95);
            let c = if i % 2 == 0 { acc } else { acc * 0.78 };
            v.push(Part::limb(V(a.sin() * 0.66, 0.06, -a.cos() * 0.66), V(b.sin() * 1.02 + w, -0.74, -b.cos() * 0.98 + wave - 0.05), 0.10, 0.19, c).shine(0.3, 24.0));
        }
        v.push(Part::ring(V(0.0, 0.02, 0.0), 0.74, 0.045, 2.2, lin(0xFFD60A)).rot(-PI / 2.0, 0.0, 0.0).shine(0.8, 50.0));
    }
    // шарф важнее: вдвоём на одной шее тесно
    if p.neck == 0 || p.neck == 4 || p.scarf > 0.01 { return; }
    let o = V(0.0, -0.43, 0.74);
    match p.neck {
        1 => {
            // бабочка
            for s in [-1.0f32, 1.0] { v.push(Part::limb(o, o + V(s * 0.23, 0.0, -0.03), 0.05, 0.12, acc).shine(0.5, 36.0)); }
            v.push(Part::ball(o + V(0.0, 0.0, 0.04), 0.07, acc * 0.7).shine(0.5, 36.0));
        }
        2 => {
            // медаль на ленте
            for s in [-1.0f32, 1.0] { v.push(Part::limb(V(s * 0.34, -0.22, 0.68), V(0.0, -0.46, 0.79), 0.035, 0.035, if s < 0.0 { lin(0x0A84FF) } else { lin(0xFF453A) }).shine(0.2, 18.0)); }
            v.push(Part::cyl(V(0.0, -0.56, 0.80), 0.135, 0.015, 0.025, GOLD).rot(PI / 2.0 + 0.25, 0.0, 0.0).metal());
            v.push(Part::cyl(V(0.0, -0.56, 0.825), 0.075, 0.015, 0.02, GOLD.mix(WHITE, 0.4)).rot(PI / 2.0 + 0.25, 0.0, 0.0).metal());
        }
        _ => {
            // ошейник с бубенчиком
            v.push(flat(Part::ring(V(0.0, -0.42, 0.0), 0.715, 0.05, PI, lin(0xE0334A))).shine(0.5, 36.0));
            v.push(Part::ball(V(0.0, -0.52, 0.78), 0.10, GOLD).metal());
        }
    }
}

fn glasses(v: &mut Vec<Part>, p: &Pose) {
    if p.glasses == 0 { return; }
    let z = 0.70;
    let (ex, ey, er) = eyes(p.skin);
    let z = if p.skin == skin::FROG { 0.46 } else { z };
    let (x, y) = (p.look_x * 0.05, ey + p.look_y * 0.04);
    let c = V(0.02, 0.02, 0.028);
    if p.glasses == 5 {
        // монокль на цепочке
        let o = V(ex + x, y, z + 0.06);
        v.push(Part::ring(o, 0.235 * er, 0.03, PI, GOLD).rot(0.0, 0.30, 0.0).metal());
        v.push(Part::limb(o + V(0.14, -0.18, 0.0), V(0.62, y - 0.52, 0.50), 0.014, 0.014, GOLD).metal());
        return;
    }
    for s in [-1.0f32, 1.0] {
        let o = V(s * ex + x, y, z - 0.02);
        if p.glasses == 3 {
            // сердечки: две дольки и остриё
            let c = lin(0xFF2D6B);
            for k in [-1.0f32, 1.0] { v.push(Part::limb(o + V(k * 0.085, 0.055, 0.07), o + V(0.0, -0.13, 0.07), 0.115, 0.03, c).shine(1.6, 110.0).cast()); }
        } else if p.glasses == 4 {
            // кино: красное и синее стекло в белой оправе
            v.push(Part::cube(o + V(0.0, 0.0, 0.05), V(0.21, 0.15, 0.012), 0.04, V(0.85, 0.85, 0.88)).rot(0.0, s * 0.30, 0.0).shine(0.3, 24.0).cast());
            v.push(Part::cube(o + V(0.0, 0.0, 0.075), V(0.17, 0.11, 0.012), 0.035, lin(if s < 0.0 { 0xFF2A2A } else { 0x1E6BFF })).rot(0.0, s * 0.30, 0.0).shine(1.6, 110.0));
        } else if p.glasses == 2 {
            // круглые: тёмное стекло в тонкой чёрной оправе; глаза под ними не рисуются
            let r = 0.215 * er;
            v.push(Part::ell(o + V(0.0, 0.0, 0.07), V(r, r, 0.035), V(0.012, 0.013, 0.02)).rot(0.0, s * 0.30, 0.0).shine(1.9, 160.0).cast());
            v.push(Part::ring(o + V(0.0, 0.0, 0.075), r, 0.026, PI, c).rot(0.0, s * 0.30, 0.0).shine(1.1, 90.0));
        } else {
            v.push(Part::ring(o + V(0.0, 0.0, 0.08), 0.235 * er, 0.032, PI, c).rot(0.0, s * 0.30, 0.0).shine(0.9, 60.0));
        }
        // дужка огибает голову: прямая уходила внутрь и торчала с боков двумя точками
        let bend = V(s * 0.775, y + 0.045, 0.40);
        v.push(Part::limb(V(s * (ex + 0.20 * er) + x, y + 0.03, z - 0.01), bend, 0.026, 0.026, c).shine(0.9, 60.0));
        v.push(Part::limb(bend, V(s * 0.868, y + 0.05, 0.02), 0.026, 0.026, c).shine(0.9, 60.0));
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
        15 => {
            // камень
            let o = hand + V(0.0, 0.14, 0.10);
            let c = V(0.22, 0.23, 0.26);
            v.push(Part::ell(o, V(0.21, 0.17, 0.18), c).rot(0.0, 0.0, 0.25).soft(0.03).shine(0.3, 20.0));
            v.push(Part::ell(o + V(0.09, 0.06, 0.04), V(0.12, 0.11, 0.12), c).soft(0.03).shine(0.3, 20.0));
        }
        16 => {
            // ножницы
            let o = hand + V(0.0, 0.16, 0.12);
            let cut = 0.16 + 0.10 * (p.time * 9.0).sin().abs();
            for s in [-1.0f32, 1.0] {
                v.push(Part::limb(o, o + V(s * cut, 0.36, 0.0), 0.045, 0.015, STEEL).metal());
                v.push(Part::ring(o + V(s * 0.11, -0.12, 0.0), 0.075, 0.026, PI, red).shine(0.8, 50.0));
            }
        }
        17 => {
            // бумага: лист с загнутым уголком
            let o = hand + V(0.0, 0.22, 0.12);
            v.push(Part::cube(o, V(0.19, 0.25, 0.004), 0.012, WHITE).rot(0.0, 0.20, -0.08).shine(0.2, 18.0).cast());
            for i in 0..3 { v.push(Part::limb(o + V(-0.12, 0.12 - i as f32 * 0.10, 0.03), o + V(0.11, 0.14 - i as f32 * 0.10, 0.0), 0.010, 0.010, lin(0x8FB4FF))); }
        }
        18 | 19 => {
            // монетка в правой или в левой лапе
            let o = if p.prop == 18 { hand } else { V(p.lx, p.ly, p.lz) } + V(0.0, 0.18, 0.10);
            v.push(Part::cyl(o, 0.135, 0.012, 0.018, GOLD).rot(PI / 2.0, (p.time * 4.0).sin() * 0.9, 0.0).metal());
        }
        20 => {
            // праздничный торт со свечой
            v.push(Part::cyl(mid + V(0.0, -0.04, 0.0), 0.36, 0.10, 0.03, V(0.95, 0.78, 0.55)).shine(0.2, 18.0).cast());
            v.push(Part::cyl(mid + V(0.0, 0.09, 0.0), 0.34, 0.03, 0.045, lin(0xFF8FC0)).shine(0.5, 36.0));
            for i in 0..6 { let a = i as f32 * TAU / 6.0; v.push(Part::ball(mid + V(a.cos() * 0.27, 0.16, a.sin() * 0.27), 0.05, if i % 2 == 0 { red } else { WHITE }).shine(0.7, 50.0)); }
            let c = mid + V(0.0, 0.34, 0.0);
            v.push(Part::limb(mid + V(0.0, 0.14, 0.0), c, 0.03, 0.03, lin(0x6BC4FF)));
            let f = 0.9 + 0.1 * (p.time * 13.0).sin();
            v.push(Part::ell(c + V(0.0, 0.09, 0.0), V(0.04, 0.075 * f, 0.04), lin(0xFFC040)).glow(0.95));
        }
        21 => {
            // кусок пиццы
            let o = hand + V(0.0, 0.12, 0.12);
            let tip = o + V(0.0, -0.20, 0.04);
            for i in 0..5 { v.push(Part::limb(o + V((i as f32 - 2.0) * 0.075, 0.17, 0.0), tip, 0.045, 0.022, lin(0xFFC94A)).shine(0.5, 34.0)); }
            v.push(Part::limb(o + V(-0.19, 0.20, 0.0), o + V(0.19, 0.20, 0.0), 0.052, 0.052, lin(0xC98544)).shine(0.2, 18.0));
            for (x, y) in [(-0.07, 0.11), (0.08, 0.08), (0.0, -0.02)] { v.push(Part::ell(o + V(x, y, 0.05), V(0.042, 0.042, 0.02), lin(0xD23A2A)).shine(0.6, 40.0)); }
        }
        22 => {
            // кружок арбуза
            let o = hand + V(0.0, 0.14, 0.12);
            v.push(Part::cyl(o, 0.17, 0.02, 0.02, lin(0xFF4D5E)).rot(PI / 2.0, 0.0, 0.0).shine(0.7, 50.0));
            v.push(Part::ring(o, 0.185, 0.035, PI, lin(0x3CB95A)).shine(0.6, 40.0));
            for i in 0..5 { let a = i as f32 * TAU / 5.0 + 0.4; v.push(Part::ell(o + V(a.cos() * 0.10, a.sin() * 0.10, 0.045), V(0.014, 0.024, 0.012), BLACK)); }
        }
        23 => {
            // печенье с шоколадом
            let o = hand + V(0.0, 0.12, 0.12);
            v.push(Part::cyl(o, 0.155, 0.02, 0.03, lin(0xD9A05B)).rot(PI / 2.0, 0.0, 0.0).shine(0.2, 18.0));
            for (x, y) in [(-0.06, 0.07), (0.07, 0.05), (0.02, -0.05), (-0.08, -0.05), (0.09, -0.07)] { v.push(Part::ball(o + V(x, y, 0.045), 0.026, lin(0x4A2A16)).shine(0.6, 40.0)); }
        }
        _ => {}
    }
}

// ---------------------------------------------------------------- лицо

const EYE_X: f32 = 0.335;
const EYE_Y: f32 = 0.10;
const FROG_X: f32 = 0.37;

/// Где глаза у облика и во сколько раз они больше обычных.
fn eyes(sk: i32) -> (f32, f32, f32) {
    match sk {
        skin::KOALA => (0.40, 0.12, 0.82), skin::SHEEP => (0.23, 0.10, 0.80), skin::CAPYBARA => (0.44, 0.17, 0.72), skin::OCTOPUS => (0.31, 0.04, 1.12),
        skin::BEE => (0.32, 0.14, 1.12), skin::CHICK => (0.33, 0.12, 0.86), skin::HAMSTER => (0.32, 0.13, 0.96), skin::FROG => (FROG_X, 0.64, 0.95), skin::OWL => (0.31, 0.16, 1.22), skin::AXOLOTL => (0.42, 0.10, 0.80), skin::ALIEN => (EYE_X, EYE_Y, 1.32), _ => (EYE_X, EYE_Y, 1.0) }
}

/// Переливы по всему телу: градиент, космос, радуга.
fn wash(kind: i32, p: V, base: V, second: V) -> V {
    match kind {
        4 => base.mix(second, step(0.55, -0.65, p.1)),
        5 => {
            let n = (p.0 * 4.1 + (p.1 * 3.3).sin() * 1.4).sin() * (p.1 * 3.7 + p.2 * 2.9).cos() * 0.5 + 0.5;
            V(0.016, 0.012, 0.07).mix(V(0.20, 0.03, 0.34), n).mix(second, (n * n * 0.45).min(0.45))
        }
        _ => {
            let k = ((0.75 - p.1) / 1.5).clamp(0.0, 0.999) * 5.0;
            let c = [0xFF5A7A, 0xFFA040, 0xFFE060, 0x5AD88A, 0x50B4FF, 0xA880FF];
            let i = k as usize;
            lin(c[i]).mix(lin(c[i + 1]), step(0.25, 0.75, k - i as f32)).mix(base, 0.12)
        }
    }
}

/// Узор на теле в точке `p`. Рисунок живёт на боках и спине и обходит лицо.
fn pattern(sc: &Scene, p: V, w: f32) -> V {
    // куда «приклеены» пятна, звёзды и сердечки: направление от центра тела и размер
    const AT: [(f32, f32, f32); 15] = [(-0.80, 0.42, 0.15), (0.82, 0.36, 0.13), (-0.30, 0.86, 0.14), (0.38, 0.80, 0.11), (-0.88, -0.22, 0.12), (0.90, -0.28, 0.15), (-0.36, -0.82, 0.12), (0.42, -0.76, 0.14),
        (0.0, 0.50, 0.16), (-0.60, 0.10, 0.15), (0.62, 0.02, 0.14), (0.05, -0.30, 0.17), (-0.42, -0.50, 0.12), (0.50, -0.55, 0.11), (-0.20, 0.98, 0.10)];
    let (base, second, kind) = (sc.base, sc.second, sc.pose.pattern);
    let aa = |d: f32| (0.5 - d / (2.0 * w)).clamp(0.0, 1.0);
    match kind {
        1 | 3 | 7 => {
            let n = p.norm();
            let mut k = 0.0f32;
            for (i, &(x, y, r)) in AT.iter().enumerate() {
                // первые восемь — спереди по краям, остальные — на спине
                let z = (1.0 - x * x - y * y).max(0.0).sqrt() * if i < 8 { 1.0 } else { -1.0 };
                let c = V(x, y, z).norm();
                if n.dot(c) < 0.9 { continue; }
                let side = V(c.2, 0.0, -c.0).norm();
                let up = V(c.1 * side.2 - c.2 * side.1, c.2 * side.0 - c.0 * side.2, c.0 * side.1 - c.1 * side.0);
                let (a, b) = (n.dot(side) * 0.8, -n.dot(up) * 0.8);
                k = k.max(aa(match kind { 1 => hyp(a, b * 1.15) - r, 3 => star(a, b, r * 1.15, 0.48), _ => heart(a / (r * 1.7), b / (r * 1.7) + 0.55) * r * 1.7 }));
            }
            base.mix(second, k * 0.9)
        }
        2 => {
            // тигриные полосы сходятся к середине клиньями
            let edge = p.0.abs().max(if p.2 < 0.0 { 1.0 } else { 0.0 });
            let f = ((p.1 * 12.0 + (edge * 5.0).sin() * 0.7).sin() + 1.0) * 0.5;
            base.mix(second, step(0.0, 0.10 + w, f - (1.18 - step(0.36, 0.95, edge) * 0.72)) * 0.92)
        }
        5 => {
            // звёздочки: по одной в клетке, мерцают
            let (a, b) = ((p.0.atan2(p.2)) * 3.4, p.1 * 4.6);
            let (i, j) = (a.floor(), b.floor());
            let h = |s: f32| { let v = ((i * 12.9898 + j * 78.233 + s) .sin() * 43758.547).abs(); v - v.floor() };
            let d = hyp(a - i - 0.2 - h(0.0) * 0.6, b - j - 0.2 - h(3.7) * 0.6);
            let glint = 0.55 + 0.45 * (sc.pose.time * (0.8 + h(5.1)) + h(9.2) * TAU).sin();
            wash(5, p, base, second).mix(WHITE * 1.4, step(0.13, 0.02, d) * glint)
        }
        4 | 6 => wash(kind, p, base, second),
        8 => {
            // белое брюшко и носочки
            base.mix(second, step(0.04, -0.04, ell2(p.0, p.1 + 0.42, 0.50, 0.40)) * step(0.0, 0.2, p.2))
        }
        _ => base,
    }
}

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

/// `solid` — доля краски, которая остаётся плотной и на стеклянном теле (глаза, рот, пятна).
struct Skin { col: V, spec: f32, gloss: f32, emit: f32, bump: V, solid: f32 }

fn put(s: &mut Skin, col: V, k: f32, spec: f32, gloss: f32) {
    if k <= 0.0 { return; }
    s.col = s.col.mix(col, k);
    s.spec += (spec - s.spec) * k;
    s.gloss += (gloss - s.gloss) * k;
    // пятна и брюшко пропускают свет вместе с телом, а глаза, рот и брови остаются плотными
    s.solid = s.solid.max(if gloss <= 36.0 && spec > 0.3 { k * 0.25 } else { k });
}

/// Узор и лицо в точке `p` на передней стороне тела. `w` — полпикселя в единицах модели (мягкость краёв).
/// Лапа вблизи: бороздки между пальцами, а на поднятой ладони — розовые подушечки.
fn toes(z: &Part, p: V, px: f32) -> V {
    if px > 0.016 { return z.col; }
    if z.kind == Kind::Cone {
        let tip = z.pos + z.ay * z.a.1;
        let up = step(-0.22, 0.05, tip.1);
        if up <= 0.0 { return z.col; }
        let l = p - tip;
        let (x, y) = (z.ax.0 * l.0 + z.ax.1 * l.1, z.ay.0 * l.0 + z.ay.1 * l.1);
        let mut d = ell2(x, y + 0.015, 0.058, 0.046);
        for i in [-1.0f32, 0.0, 1.0] { d = d.min(ell2(x - i * 0.055, y - 0.075 + i * i * 0.018, 0.023, 0.027)); }
        return z.col.mix(V(0.95, 0.40, 0.46), step(0.008, -0.008, d) * step(0.03, 0.07, l.2) * up);
    }
    let l = p - z.pos;
    let d = ((l.0.abs() - z.a.0 * 0.30).abs()).max(-l.2 + z.a.2 * 0.55);
    // неглубокая ложбинка в нижней половине лапы: длинные тёмные полосы вблизи выглядели царапинами
    let low = step(-z.a.1 * 0.7, 0.0, l.1 + z.a.1 * 0.4) * step(z.a.1 * 0.30, -z.a.1 * 0.35, l.1);
    z.col * (1.0 - 0.26 * step(0.036, 0.0, d) * low)
}

fn face(sc: &Scene, p: V, w: f32) -> Skin {
    use skin::*;
    let pose = &sc.pose;
    let sk = pose.skin;
    let aa = |d: f32| (0.5 - d / (2.0 * w)).clamp(0.0, 1.0);
    let paint = if pose.pattern == 0 { sc.base } else { pattern(sc, p, w) };
    let mut s = Skin { col: paint, spec: if sk == ROBOT { 0.9 } else { 0.55 }, gloss: 46.0, emit: 0.0, bump: V::default(), solid: 0.0 };
    if sk == BEE {
        // две полоски вокруг брюшка, обе ниже рта: на мордочке им делать нечего
        let d = (p.1 + 0.47).abs().min((p.1 + 0.72).abs()) - 0.066;
        put(&mut s, V(0.045, 0.035, 0.03), aa(d), 0.4, 36.0);
    }
    if p.2 < 0.05 { return s; }
    let front = step(0.05, 0.22, p.2);
    let (u, v) = (p.0 - pose.look_x * 0.05, p.1 - pose.look_y * 0.04);
    let light = sc.base.mix(WHITE, 0.62);

    // окрас
    match sk {
        CAT => {
            put(&mut s, light, step(0.04, -0.04, ell2(u, v + 0.20, 0.34, 0.20)) * front, 0.4, 36.0);
            // полосы на боках и светлая грудка
            put(&mut s, light, step(0.05, -0.05, ell2(p.0, p.1 + 0.60, 0.30, 0.24)) * front, 0.4, 36.0);
            for (y, l) in [(0.20f32, 0.15f32), (0.06, 0.19)] {
                put(&mut s, sc.base * 0.45, aa(seg(p.0.abs(), p.1, (0.74, y + 0.02), (0.74 - l, y - 0.03), 0.026)) * 0.8 * front, 0.4, 36.0);
            }
            for (x, l) in [(0.0f32, 0.20f32), (-0.15, 0.14), (0.15, 0.14)] {
                put(&mut s, sc.base * 0.45, aa(seg(p.0, p.1, (x, 0.66), (x * 0.86, 0.66 - l), 0.032)) * 0.8 * front, 0.4, 36.0);
            }
        }
        DOG => {
            // белая проточина на лбу, мордочка и грудка
            let d = ell2(u, v + 0.18, 0.31, 0.22).min(ell2(p.0, p.1 - 0.36, 0.10 + 0.05 * (0.5 - p.1).max(0.0), 0.42)).min(ell2(p.0, p.1 + 0.62, 0.34, 0.28));
            put(&mut s, WHITE.mix(sc.base, 0.06), step(0.02, -0.02, d) * front, 0.4, 36.0);
        }
        KOALA => put(&mut s, WHITE.mix(sc.base, 0.18), step(0.05, -0.05, ell2(p.0, p.1 + 0.52, 0.42, 0.30)) * front, 0.4, 36.0),
        HAMSTER => {
            let d = ell2(u.abs() - 0.40, v + 0.22, 0.30, 0.24).min(ell2(p.0, p.1 + 0.42, 0.46, 0.42));
            put(&mut s, WHITE.mix(sc.base, 0.08), step(0.03, -0.03, d) * front, 0.4, 36.0);
            put(&mut s, sc.base * 0.55, step(0.02, -0.02, ell2(p.0, p.1 - 0.66, 0.07, 0.26)) * front * 0.8, 0.4, 36.0);
        }
        CAPYBARA => {
            put(&mut s, sc.base * 0.66, step(0.06, -0.06, ell2(u, v + 0.08, 0.36, 0.24)) * front * 0.8, 0.4, 36.0);
            put(&mut s, light, step(0.06, -0.06, ell2(p.0, p.1 + 0.60, 0.40, 0.22)) * front * 0.5, 0.4, 36.0);
        }
        SHEEP => put(&mut s, WOOL_FACE, step(0.02, -0.02, ell2(p.0, p.1 + 0.02, 0.47, 0.45)) * step(0.30, 0.42, p.2), 0.4, 36.0),
        DRAGON => {
            let d = ell2(p.0, p.1 + 0.46, 0.42, 0.34);
            put(&mut s, light, step(0.03, -0.03, d) * front, 0.4, 36.0);
            // пластины на брюшке
            let y = (p.1 / 0.115).rem_euclid(1.0) - 0.5;
            put(&mut s, sc.base * 0.8, aa(y.abs() * 0.115 - 0.008) * step(0.0, -0.03, d) * front * 0.55 * step(-0.22, -0.28, p.1), 0.4, 36.0);
        }
        OCTOPUS => for (x, y, r) in [(-0.44f32, 0.44f32, 0.075f32), (-0.30, 0.57, 0.05), (0.42, 0.47, 0.06), (0.56, 0.30, 0.04)] {
            put(&mut s, light, aa(hyp(p.0 - x, p.1 - y) - r) * front * 0.75, 0.4, 36.0);
        },
        RACCOON => {
            // маска и белые брови
            put(&mut s, WHITE, step(0.02, -0.02, ell2(u, v - 0.02, 0.74, 0.32).min(ell2(u, v + 0.18, 0.27, 0.19))) * front, 0.4, 36.0);
            for side in [-1.0f32, 1.0] {
                let (x, y) = (u - side * (EYE_X + 0.05), v - EYE_Y + 0.05);
                let (n, c) = (0.62 * side).sin_cos();
                put(&mut s, sc.base * 0.10, step(0.015, -0.015, ell2(x * c - y * n, x * n + y * c, 0.21, 0.29)) * front, 0.4, 36.0);
            }
        }
        CHICK => put(&mut s, light, step(0.08, -0.08, ell2(p.0, p.1 + 0.50, 0.44, 0.30)) * front * 0.7, 0.4, 36.0),
        BLOB => {
            // светлое брюшко и пузырьки в толще
            put(&mut s, light, step(0.16, -0.16, ell2(p.0, p.1 + 0.52, 0.44, 0.28)) * front * 0.55, 0.6, 50.0);
            if w < 0.016 {
                for (x, y, r) in [(-0.47f32, -0.26f32, 0.055f32), (-0.36, -0.42, 0.032), (0.50, -0.20, 0.040), (0.40, 0.46, 0.045), (0.50, 0.36, 0.024)] {
                    let d = hyp(p.0 - x, p.1 - y);
                    put(&mut s, light, (aa((d - r).abs() - 0.007) * 0.75 + aa(hyp(p.0 - x + r * 0.35, p.1 - y - r * 0.35) - r * 0.25)).min(1.0) * front, 0.7, 60.0);
                }
            }
        }
        GHOST => {
            // мягкие складки простыни и веснушки
            for x in [-0.42f32, -0.14, 0.16, 0.44] {
                let d = (p.0 - x - (p.1 * 7.0 + x * 9.0).sin() * 0.02).abs() - 0.012;
                put(&mut s, sc.base * 0.80, step(0.05, 0.0, d) * step(-0.36, -0.62, p.1) * front * 0.6, 0.4, 36.0);
            }
        }
        ALIEN => {
            put(&mut s, light, step(0.08, -0.08, ell2(p.0, p.1 + 0.50, 0.42, 0.28)) * front * 0.75, 0.4, 36.0);
            // светящиеся точки дугой по бокам
            for side in [-1.0f32, 1.0] {
                for i in 0..4 {
                    let a = 0.30 - i as f32 * 0.24;
                    let k = aa(hyp(p.0 - side * 0.63 * a.cos(), p.1 + 0.05 - a.sin() * 0.62) - (0.045 - i as f32 * 0.006)) * front;
                    put(&mut s, lin(0xE9FFB0), k, 0.6, 50.0);
                    s.emit += k * 0.35;
                }
            }
        }
        UNICORN => {
            put(&mut s, lin(0xFFD6EA), step(0.10, -0.10, ell2(p.0, p.1 + 0.52, 0.40, 0.26)) * front * 0.7, 0.4, 36.0);
            // звёздочка на боку
            if w < 0.016 { for (x, y, r, c) in [(-0.50f32, -0.24f32, 0.075f32, 0xFFC93Cu32), (-0.38, -0.40, 0.045, 0xFF8FC0), (0.53, -0.28, 0.055, 0x8FD0FF)] { put(&mut s, lin(c), aa(star(p.0 - x, p.1 - y, r, 0.5)) * front, 0.5, 40.0); } }
        }
        DINO => {
            let d = ell2(p.0, p.1 + 0.46, 0.44, 0.33);
            put(&mut s, light, step(0.03, -0.03, d) * front, 0.4, 36.0);
            let y = (p.1 / 0.115).rem_euclid(1.0) - 0.5;
            put(&mut s, sc.base * 0.8, aa(y.abs() * 0.115 - 0.008) * step(0.0, -0.03, d) * front * 0.55 * step(-0.24, -0.30, p.1), 0.4, 36.0);
        }
        BUNNY | FROG | AXOLOTL => put(&mut s, light, step(0.05, -0.05, ell2(p.0, p.1 + 0.46, 0.44, 0.30)) * front * 0.9, 0.4, 36.0),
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
        BEAR => {
            put(&mut s, light, step(0.03, -0.03, ell2(u, v + 0.17, 0.30, 0.21)) * front, 0.4, 36.0);
            // месяц на груди
            let moon = ell2(p.0, p.1 + 0.50, 0.30, 0.17).max(-ell2(p.0, p.1 + 0.40, 0.30, 0.15));
            put(&mut s, light, step(0.015, -0.015, moon) * front, 0.4, 36.0);
        }
        OWL => {
            // светлые круги вокруг глаз и пёрышки на груди
            let (ex, ey, _) = eyes(OWL);
            for (i, dy) in [0.36f32, 0.50, 0.64].iter().enumerate() {
                let x = (p.0 / 0.16 + i as f32 * 0.5).rem_euclid(1.0) - 0.5;
                put(&mut s, light, aa(arc(x * 0.16, p.1 + dy, 0.055, -0.05, 0.018)) * front * step(0.42, 0.34, p.0.abs()), 0.4, 36.0);
            }
            put(&mut s, light, step(0.02, -0.02, hyp(u.abs() - ex, v - ey) - 0.30) * front, 0.4, 36.0);
        }
        PENGUIN => {
            let d = ell2(u.abs() - 0.28, v - 0.08, 0.34, 0.36).min(ell2(p.0, p.1 + 0.34, 0.56, 0.48));
            put(&mut s, WHITE, step(0.012, -0.012, d) * front, 0.4, 36.0);
            // золотистый воротничок
            put(&mut s, lin(0xFFD15C), step(0.0, -0.05, d) * step(0.10, 0.0, (p.1 + 0.36).abs()) * step(0.24, 0.46, p.0.abs()) * front * 0.8, 0.4, 36.0);
        }
        ROBOT => {
            // экран вместо лица
            let d = hyp((u.abs() - 0.47).max(0.0), ((v - 0.04).abs() - 0.22).max(0.0)) - 0.15;
            put(&mut s, V(0.09, 0.095, 0.12), aa(d - 0.035) * front, 0.9, 50.0);
            put(&mut s, V(0.006, 0.008, 0.016), aa(d) * front, 1.5, 120.0);
        }
        _ => {}
    }
    // усы, веснушки и крапинки: видны только крупно, на маленьком персонаже их не считаем
    if w < 0.016 {
        match sk {
            CAT | BUNNY | HAMSTER | FOX | RACCOON => for side in [-1.0f32, 1.0] {
                for i in 0..3 {
                    let y = v + 0.12 + i as f32 * 0.055;
                    let x = u * side;
                    let d = seg(x, y, (0.30, 0.0), (0.58, 0.035 - i as f32 * 0.035), 0.009);
                    put(&mut s, if sk == RACCOON { WHITE } else { sc.base * 0.22 }, aa(d) * front * 0.55, 0.3, 30.0);
                }
                // точки у основания усов
                for (dx, dy) in [(0.12f32, 0.0f32), (0.16, 0.05), (0.18, -0.03)] {
                    put(&mut s, sc.base * 0.25, aa(hyp(u * side - dx, v + 0.20 + dy) - 0.009) * front * 0.5, 0.3, 30.0);
                }
            },
            DINO | FROG | ALIEN | AXOLOTL | DRAGON => for (x, y, r) in [(-0.50f32, 0.42f32, 0.055f32), (-0.38, 0.54, 0.035), (0.46, 0.46, 0.045), (0.57, 0.33, 0.03), (0.34, 0.58, 0.028)] {
                put(&mut s, sc.base * 0.62, step(0.012, -0.012, hyp(p.0 - x, p.1 - y) - r) * front * 0.6, 0.4, 36.0);
            },
            ROBOT => {
                // винтики по углам корпуса и щель динамика
                for (x, y) in [(-0.66f32, 0.52f32), (0.66, 0.52), (-0.66, -0.50), (0.66, -0.50)] {
                    let d = hyp(p.0 - x, p.1 - y);
                    put(&mut s, sc.base * 0.45, aa(d - 0.036) * front, 0.9, 60.0);
                    put(&mut s, sc.base * 0.12, aa(((p.0 - x) + (p.1 - y)).abs() * 0.707 - 0.006) * aa(d - 0.028) * front, 0.4, 40.0);
                }
                for i in 0..5 { put(&mut s, sc.base * 0.18, aa(seg(p.0, p.1, (-0.14 + i as f32 * 0.07, -0.50), (-0.14 + i as f32 * 0.07, -0.54), 0.018)) * front, 0.4, 40.0); }
            }
            _ => {}
        }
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
    let (eye_x, eye_y, big) = eyes(sk);
    let er = 0.176 * pose.eye * big;
    for side in [-1.0f32, 1.0] {
        let (kind, open) = if side < 0.0 { (pose.eye_l, pose.open_l) } else { (pose.eye_r, pose.open_r) };
        let (x, y) = (u - side * eye_x, v - eye_y);
        if x.abs() > er * 2.2 || y.abs() > er * 2.6 || pose.glasses == 2 { continue; }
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
                if k <= 0.0 && (d > 0.05 || led) { continue; }
                if led { put(&mut s, ink, k, 0.5, 40.0); lit(&mut s, k); continue; }
                if kind == 9 {
                    // распахнутые от страха: белок, ободок и крошечный зрачок
                    put(&mut s, DARK, k, 0.8, 80.0);
                    put(&mut s, WHITE, aa(d + pen * 0.7) * front, 1.0, 90.0);
                    put(&mut s, DARK, aa(hyp(x - pose.look_x * er * 0.4, y - pose.look_y * er * 0.4) - er * 0.30) * front, 1.0, 90.0);
                } else {
                    // тёмный глаз с подсветкой снизу, как у фигурки
                    let g = step(0.5, -1.0, y / ry) * 0.75;
                    let iris = sc.iris;
                    put(&mut s, DARK.mix(iris * 0.35, g), k, 1.2, 110.0);
                    // радужка светлеет книзу, как у живого глаза, зрачок остаётся тёмным
                    let (ix, iy) = (x - pose.look_x * er * 0.10, y - pose.look_y * er * 0.10 + ry * 0.06);
                    let ring = step(0.10, -0.10, ell2(ix, iy, rx * 0.80, ry * 0.82) / er);
                    put(&mut s, (iris * (0.45 + 1.25 * step(0.55, -0.95, iy / ry))).mix(DARK, 0.10), ring * k * 0.92, 1.2, 110.0);
                    if w < 0.016 {
                        // волокна радужки, тёмный ободок и светлое кольцо у зрачка
                        let a = iy.atan2(ix);
                        let q = ell2(ix, iy, rx * 0.80, ry * 0.82) / er;
                        let fibre = (a * 19.0 + (a * 5.0).sin() * 1.7).sin() * 0.5 + 0.5;
                        put(&mut s, iris * 1.7, fibre * fibre * ring * step(-0.02, -0.16, q) * k * 0.40, 1.2, 110.0);
                        put(&mut s, DARK, step(0.10, 0.02, (q + 0.02).abs()) * k * 0.65, 1.2, 110.0);
                        // свет собирается полумесяцем внизу радужки
                        let moon = ell2(ix, iy + ry * 0.16, rx * 0.62, ry * 0.56).max(-ell2(ix, iy - ry * 0.06, rx * 0.66, ry * 0.56));
                        put(&mut s, iris.mix(WHITE, 0.55) * 1.35, step(0.03, -0.03, moon) * k * 0.60, 1.0, 90.0);
                    }
                    put(&mut s, DARK, step(0.12, -0.12, ell2(ix, iy, rx * 0.46, ry * 0.50) / er) * k, 1.2, 110.0);
                    // тень от века сверху
                    put(&mut s, DARK, step(0.35, 1.0, y / ry) * k * 0.55, 1.0, 90.0);
                    if open > 0.3 {
                        let (hx, hy) = (-rx * 0.30 + pose.look_x * 0.02, ry * 0.36 + pose.look_y * 0.02);
                        put(&mut s, V(2.0, 2.0, 2.0), aa(ell2(x - hx, y - hy, rx * 0.36, ry * 0.31)) * k, 0.0, 20.0);
                        put(&mut s, V(1.2, 1.2, 1.3), aa(hyp(x - rx * 0.36, y + ry * 0.42) - rx * 0.15) * k, 0.0, 20.0);
                        put(&mut s, V(1.1, 1.1, 1.2), aa(hyp(x - rx * 0.10, y + ry * 0.66) - rx * 0.065) * k * 0.8, 0.0, 20.0);
                    }
                }
                s.bump = s.bump.mix(V(x / rx, y / ry, 0.0) * 0.55, k);
                if w < 0.016 && kind != 9 && open > 0.3 {
                    // верхнее веко: линия толще к наружному углу и складка над ней
                    let out = (x * side / rx).clamp(-1.0, 1.0);
                    let e = ell2(x, y, rx * 1.02, ry * 1.02).max(y - top);
                    let lash = (e.abs() - 0.010 - 0.013 * (out + 1.0) * 0.5) .max(ry * 0.10 - y);
                    put(&mut s, if sk == PANDA { BLACK } else { sc.base * 0.05 }, aa(lash) * front * 0.92, 0.5, 40.0);
                }
            }
        }
    }

    // брови
    if pose.brow > 0.02 {
        for side in [-1.0f32, 1.0] {
            let ang = if side < 0.0 { pose.brow_l } else { pose.brow_r };
            let x = (u - side * eye_x) * side;
            let y = v - eye_y - er * 1.16 - 0.095 - pose.brow_y * 0.12 - ang * x * 0.9;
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
    let omega = if matches!(sk, CAT | BUNNY | PANDA | FOX | BEAR | DOG | HAMSTER | RACCOON | SHEEP) { (1.0 - pose.mouth_o * 3.0).max(0.0) * pose.mouth_c.clamp(0.0, 1.0) } else { 0.0 };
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
    if !led && w < 0.016 {
        // ямочки в уголках и мягкая тень под губой
        let dim = hyp(x.abs() - mw - 0.030, y - pose.mouth_c * mw * 0.34);
        put(s, sc.base * 0.55, step(0.040, 0.0, dim) * smile * front * 0.55, 0.4, 36.0);
        put(s, sc.base * 0.60, step(0.075, 0.0, (y - lo + 0.055).abs()) * step(mw * 0.9, mw * 0.3, x.abs()) * front * 0.22, 0.4, 36.0);
    }
    if k > 0.0 {
        let open = half > 0.03 && !led;
        let col = if led { ink } else if open { V(0.11, 0.010, 0.020) } else if sk == PANDA { DARK } else { sc.base.mix(DARK, 0.93) };
        put(s, col, k, 0.3, 30.0);
        if led { s.emit += (1.0 - s.emit) * k * if pose.mouth_o > 0.05 && d < -0.03 { 0.35 } else { 1.0 }; }
        if open {
            let fill = |e: f32| aa(d + pen * 0.55).min(aa(e)) * front;
            if pose.tongue > 0.01 { put(s, V(0.95, 0.20, 0.26), fill(ell2(x, y - lo, mw * 0.72, half * 0.95 * pose.tongue)), 0.9, 60.0);
                // бороздка и блик на языке
                let mid = fill(ell2(x, y - lo, mw * 0.62, half * 0.80 * pose.tongue));
                put(s, V(0.62, 0.08, 0.14), mid * aa(x.abs() - 0.006) * 0.7, 0.9, 60.0);
                put(s, V(1.0, 0.62, 0.66), mid * aa(ell2(x + mw * 0.26, y - lo - half * 0.45 * pose.tongue, mw * 0.13, half * 0.16)) * 0.8, 0.9, 60.0);
            }
            if pose.teeth > 0.01 { put(s, WHITE, fill(hi - half * 0.36 * pose.teeth - y), 0.9, 70.0); }
            if matches!(sk, CAT | FOX | DINO | DRAGON | RACCOON | DOG) {
                // клычки
                let t = (x.abs() - mw * 0.50).abs() / (mw * 0.13) + (hi - y) / (half * 0.38).max(1e-3);
                put(s, WHITE, fill((t - 1.0) * 0.05), 0.9, 70.0);
            }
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
/// Цвет с прозрачностью, расстояние и «что здесь»: краска и тело. По последнему видно, край это или плавная тень.
type Hit = ([f32; 4], f32, f32);
const MISS: Hit = ([0.0; 4], 1e9, -9.0);

/// Тела, которые вообще встречаются на строке картинки от `lo` до `hi`.
/// Больше частей у персонажа не бывает (проверяет тест every_look_draws).
const MAX: usize = 112;
struct Row { list: [u8; MAX], n: usize }
fn row(sc: &Scene, lo: f32, hi: f32) -> Row {
    let mut r = Row { list: [0; MAX], n: 0 };
    for (i, q) in sc.parts.iter().enumerate().take(MAX) {
        if q.sy - q.sr < hi && q.sy + q.sr > lo { r.list[r.n] = i as u8; r.n += 1; }
    }
    r
}

/// Один луч через точку (x, y) на плоскости модели; `near` — откуда начинать, если соседи уже посчитаны.
#[inline(always)]
fn ray(sc: &Scene, row: &Row, x: f32, y: f32, near: f32) -> Hit {
    let mut live = [0u8; MAX];
    let mut n = 0;
    let eye = V(0.0, 0.0, CAM);
    let mut dir = V::default();
    let (mut from, mut to) = (1e9f32, 0.0f32);
    for &i in &row.list[..row.n] {
        let q = &sc.parts[i as usize];
        let (dx, dy) = (x - q.sx, y - q.sy);
        if dx * dx + dy * dy > q.sr * q.sr { continue; }
        if n == 0 { dir = V(x, y, -CAM).norm(); }
        // где луч входит в шар вокруг тела и где выходит
        let c = q.wc - eye;
        let b = c.dot(dir);
        let h = q.wr * q.wr - (c.dot(c) - b * b);
        if h <= 0.0 { continue; }
        let h = h.sqrt();
        live[n] = i;
        n += 1;
        from = from.min(b - h);
        to = to.max(b + h);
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
    let mut skim = (1e9f32, 0);
    for _ in 0..56 {
        let (e, at) = map(&sc.parts, live, o + d * t, time);
        if e < eps { hit = Some(at); break; }
        skim = (e, at);
        t += e * sc.smin * 0.96;
        if t > to { skim.0 = 1e9; break; }
    }
    // луч скользил вдоль бока, и шаги кончились: это край тела, а не пустота за ним
    if skim.0 < 0.03 && hit.is_none() { hit = Some(skim.1); }
    let Some(at) = hit else { return MISS };
    let p = o + d * t;
    let q = &sc.parts[at];
    // кто из слитых тел рядом: только они влияют на нормаль и цвет
    let (mut close, mut dist, mut m) = ([0u8; MAX], [0.0f32; MAX], 0);
    let tap = 0.004f32.max(sc.px * 0.35);
    let (mut soft, mut g) = (1e9f32, V::default());
    if q.blend > 0.0 {
        for &i in live {
            let z = &sc.parts[i as usize];
            let (c, far) = (p - z.bc, z.br + 0.24);
            if z.blend <= 0.0 || c.dot(c) > far * far { continue; }
            let e = z.dist(p, time);
            if e >= 0.22 { continue; }
            (close[m], dist[m]) = (i, e.max(0.0));
            m += 1;
            // плавное слияние — как в map, только вместе с наклоном поверхности
            let h = (z.blend - (soft - e).abs()).max(0.0) / z.blend;
            let k = if e < soft { 1.0 - h * 0.5 } else { h * 0.5 };
            if k > 0.0 { g = g * (1.0 - k) + z.slope(p, time, tap) * k; }
            soft = soft.min(e) - h * h * z.blend * 0.25;
        }
    }
    let close = &close[..m];
    if m == 0 { g = q.slope(p, time, tap); }
    let g = g.over(sc.s);
    let mut nrm = (sc.r[0] * g.0 + sc.r[1] * g.1 + sc.r[2] * g.2).norm();
    if nrm.dot(dir) > 0.0 { nrm = (nrm - dir * nrm.dot(dir)).norm(); }

    // чем покрашено: у слитых тел цвета перетекают
    let mut s = Skin { col: q.col, spec: q.spec, gloss: q.gloss, emit: q.emit, bump: V::default(), solid: if q.blend > 0.0 { 0.0 } else { 1.0 } };
    if q.blend > 0.0 {
        let (mut sum, mut col, mut k_body) = (1e-6f32, V::default(), 0.0f32);
        for (&i, &e) in close.iter().zip(&dist) {
            let z = &sc.parts[i as usize];
            let k = (-e * 46.0).exp();
            sum += k;
            if z.body { k_body += k } else { col += if z.toes { toes(z, p, sc.px) } else { z.col } * k; }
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
    let key = (s.col.0 * 0.3 + s.col.1 * 0.5 + s.col.2 * 0.2 + s.emit).max(0.0).sqrt() + if q.blend > 0.0 { 0.0 } else { 3.0 * (at + 1) as f32 };
    (light(&s, q, nrm, dir, shade, occ, sc, world, p), t, key)
}

#[allow(clippy::too_many_arguments)]
fn light(s: &Skin, q: &Part, n: V, dir: V, shade: f32, occ: f32, sc: &Scene, world: V, p: V) -> [f32; 4] {
    let mut base = s.col;
    let v = -dir;
    // мягкая шёрстка и покрытие — только на самом персонаже: вещи и экран робота из своих материалов
    let skin_of = q.blend > 0.0;
    let mat = if !skin_of || q.metal > 0.0 { 1 } else { sc.pose.mat };
    let bare = 1.0 - s.solid.clamp(0.0, 1.0);
    let mut n = n;
    if mat == 2 {
        // ворс: шум вытянут сверху вниз, поэтому читается прядками, а не камешками; вдали гаснет, чтобы не рябило
        let k = bare * step(0.022, 0.006, sc.px);
        let at = |x: f32, y: f32| noise(V((p.0 + x) * 62.0, (p.1 + y) * 17.0 + p.0 * 6.0, p.2 * 62.0)) * 0.7 + noise(V((p.0 + x) * 24.0, (p.1 + y) * 9.0, p.2 * 24.0)) * 0.3;
        let (a, b, d) = (at(0.0, 0.0), at(0.008, 0.0), at(0.0, 0.02));
        n = (n + (sc.r[0] * (a - b) + sc.r[1] * ((a - d) * 0.6)) * (0.75 * k)).norm();
        base = base * (1.0 + (a - 0.5) * 0.46 * k);
    }
    let mut wet = 0.0;
    if mat == 0 && bare > 0.0 {
        // у мягкого персонажа своя фактура: короткий мех, чешуя, перья, влажная кожа, кудри или шлифованный металл
        use skin::*;
        let k = bare * step(0.020, 0.007, sc.px);
        match sc.pose.skin {
            CAT | BUNNY | PANDA | FOX | BEAR | DOG | KOALA | HAMSTER | CAPYBARA | RACCOON | UNICORN | BEE if k > 0.0 => {
                let at = |x: f32, y: f32| noise(V((p.0 + x) * 88.0 + (p.1 * 9.0).sin(), (p.1 + y) * 23.0, p.2 * 60.0));
                let (a, b, d) = (at(0.0, 0.0), at(0.006, 0.0), at(0.0, 0.016));
                n = (n + (sc.r[0] * (a - b) + sc.r[1] * ((a - d) * 0.5)) * (0.42 * k)).norm();
                base = base * (1.0 + (a - 0.5) * 0.20 * k);
            }
            SHEEP if k > 0.0 => {
                let at = |x: f32, y: f32| noise(V((p.0 + x) * 19.0, (p.1 + y) * 19.0, p.2 * 19.0));
                let (a, b, d) = (at(0.0, 0.0), at(0.016, 0.0), at(0.0, 0.016));
                n = (n + (sc.r[0] * (a - b) + sc.r[1] * (a - d)) * (1.1 * k)).norm();
                base = base * (1.0 + (a - 0.6) * 0.16 * k);
            }
            sk @ (DINO | DRAGON | OWL | PENGUIN | CHICK) if k > 0.0 => {
                // ряды внахлёст: каждая чешуйка (или перо) чуть приподнята к нижнему краю
                let scale = matches!(sk, DINO | DRAGON);
                let hard = if scale { 1.0 } else { 0.50 * step(0.55, 0.25, base.2.min(base.1)) };
                let (sx, sy) = if scale { (0.105, 0.062) } else { (0.135, 0.092) };
                let row = (p.1 / sy).floor();
                let around = p.0.atan2(p.2.abs() + 0.35) * 0.95;
                let x = (around / sx + 0.5 * (row as i32 & 1) as f32).rem_euclid(1.0) - 0.5;
                // нижний край чешуйки — полукруг; сразу под ним тень, по самому краю светлая кромка
                let y = 1.0 - (p.1 / sy).rem_euclid(1.0);
                let e = y - 0.92 * (1.0 - 4.0 * x * x).max(0.0).sqrt();
                let under = if e > 0.0 { step(0.55, 0.0, e) } else { 0.0 };
                let lip = if e > 0.0 { 0.0 } else { step(-0.45, 0.0, e) };
                n = (n + (sc.r[0] * (x * 0.22) - sc.r[1] * (lip * 0.16)) * (k * hard)).norm();
                base = base * (1.0 + (0.10 * lip - 0.24 * under) * hard * k);
                if scale { wet = 0.18; }
            }
            sk @ (FROG | AXOLOTL | OCTOPUS | ALIEN | BLOB) => {
                // влажная кожа: крупные разводы и живой блик
                wet = if sk == BLOB { 0.55 } else { 0.38 };
                if k > 0.0 { base = base * (1.0 + (noise(V(p.0 * 9.0, p.1 * 9.0, p.2 * 9.0)) - 0.5) * 0.14 * k); }
            }
            ROBOT if k > 0.0 => {
                let a = noise(V(p.0 * 5.0, p.1 * 120.0, p.2 * 5.0));
                base = base * (1.0 + (a - 0.5) * 0.12 * k);
                wet = 0.35;
            }
            _ => {}
        }
    }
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
    // бархатный край: у мягкой поверхности светится не полоска, а широкая кайма
    let velvet = match mat { 0 => 0.34, 2 => 0.55, _ => 0.0 } * bare;
    // чёрному меху кайма почти не нужна — иначе он сереет
    let pale = 0.22 + 0.78 * step(0.0, 0.22, base.0.max(base.1).max(base.2));
    let velvet = velvet * pale;
    if velvet > 0.0 { c += base.mix(WHITE, 0.30) * ((1.0 - ndv) * (1.0 - ndv) * velvet * (0.35 + 0.65 * sky) * occ); }
    // контровой свет сзади: отделяет фигурку от тёмного острова
    let back = (n.dot(V(0.62, 0.30, -0.72)) + 0.10).max(0.0) * (1.0 - ndv);
    c += V(0.62, 0.74, 1.0).mix(base, 0.35) * (back * 0.75 * occ);
    let coat = match mat { 0 => 1.0 - (0.80 - wet) * bare, 2 => 1.0 - 0.97 * bare, _ => 1.0 };
    if mat == 0 {
        // широкий матовый блик вместо стеклянного «окна»
        let nh = n.dot((KEY + v).norm()).max(0.0);
        c += V(1.0, 0.98, 0.95) * (nh.powi(9) * 0.16 * bare * pale * shade);
    }
    if mat == 3 {
        // жидкое стекло: свет проходит насквозь и собирается с дальней от лампы стороны, край ловит отражения
        let through = (0.35 - n.dot(V(KEY.0, KEY.1, 0.0).norm())).max(0.0);
        let rich = base * base.mix(WHITE, 0.35);
        let edge = (1.0 - ndv).powi(3);
        let glow = rich * 0.75 + base.mix(WHITE, 0.30) * (through * through * 0.85) + V(0.75, 0.88, 1.0) * (edge * 0.85);
        c = c.mix(glow, bare * 0.85);
    }
    if s.spec * coat > 0.0 {
        let nh = n.dot((KEY + v).norm());
        let spot = if nh > 0.75 { nh.powf(s.gloss * 1.6) * 0.75 } else { 0.0 };
        // отражение окна: мягкий прямоугольник света сверху слева и узкая полоса снизу справа
        let r = dir - n * (2.0 * n.dot(dir));
        let win = step(0.16, 0.06, (r.0 + 0.46).abs() - 0.13) * step(0.16, 0.06, (r.1 - 0.70).abs() - 0.12) * if r.2 > -0.2 { 1.0 } else { 0.0 };
        let low = step(0.30, 0.0, (r.1 + 0.55).abs()) * step(0.1, 0.8, r.0) * 0.14;
        let fres = (0.45 + 0.55 * (1.0 - ndv).powi(4)).max(0.6);
        let tone = if q.metal > 0.0 { base.mix(WHITE, 0.4) * 1.5 } else { V(1.0, 1.0, 1.0) };
        c += tone * ((spot + win * 0.55 * fres + low) * s.spec * coat * (0.4 + 0.6 * shade));
        if q.metal > 0.0 { c += base * (step(-0.2, 0.5, r.1) * 0.55); }
    }
    c = c.mix(base * 1.7 + V(0.05, 0.05, 0.05), s.emit.min(1.0));
    let mut a = sc.pose.alpha.clamp(0.0, 1.0);
    if sc.pose.skin == skin::GHOST && q.blend > 0.0 { a *= 0.96 - 0.50 * step(-0.15, -0.95, p.1); }
    if mat == 3 {
        // середина прозрачнее края; там, где горит блик, стекло плотное
        let hot = n.dot((KEY + v).norm()).max(0.0).powi(40);
        a *= 1.0 - bare * 0.34 * ndv * (1.0 - hot);
    }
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
        p.foot_l, p.foot_r, p.ear_l, p.ear_r, p.tail, p.hat_y, p.shadow, p.scarf, p.wing];
    f.iter().all(|v| v.is_finite() && v.abs() < 1e6) && p.scale > 1.0 && p.eye > 0.05
}

struct View { w: usize, cx: f32, cy: f32 }

/// Что рисует строка: лучи через середины точек, через каждую вторую точку, через пропущенные точки (гладкое — средним
/// из соседей) или через нужные углы (сглаживание).
#[derive(Clone, Copy)]
enum Pass<'a> { Middle, Coarse, Fill(&'a [Hit], usize), Corner(&'a [f32]) }

const SKIP: f32 = 1e9;
/// Вес середины точки против четырёх её углов.
const MID: f32 = 0.36;

#[inline(always)]
fn line(sc: &Scene, v: &View, pass: Pass, y: usize, out: &mut [Hit]) {
    let at = |x: f32, y: f32| ((x - v.cx) * sc.px, (v.cy - y) * sc.px);
    let (mid, skip) = match pass { Pass::Corner(_) => (0.0, 1.0), Pass::Coarse => (0.5, 2.0), _ => (0.5, 1.0) };
    let b = at(0.0, y as f32 * skip + mid).1;
    let near_row = row(sc, b, b);
    if near_row.n == 0 { return; }
    for (x, o) in out.iter_mut().enumerate() {
        let near = match pass {
            Pass::Corner(need) => need[y * (v.w + 1) + x],
            Pass::Fill(c, cw) => {
                if let Some(h) = between(c, cw, x, y) { *o = h; continue; }
                0.0
            }
            _ => 0.0,
        };
        if near < SKIP { *o = ray(sc, &near_row, at(x as f32 * skip + mid, 0.0).0, b, near); }
    }
}

/// Точка между посчитанными через одну: там, где все соседи — одна и та же гладкая поверхность, хватает среднего.
#[inline(always)]
fn between(c: &[Hit], cw: usize, x: usize, y: usize) -> Option<Hit> {
    let k = y / 2 * cw + x / 2;
    if x % 2 == 0 && y % 2 == 0 { return Some(c[k]); }
    let (r, d) = (x % 2, y % 2 * cw);
    if x / 2 + r >= cw || k + d + r >= c.len() { return None; }
    let n = [c[k], c[k + r], c[k + d], c[k + d + r]];
    let (mut lo, mut hi) = (n[0], n[0]);
    for q in &n[1..] {
        for i in 0..4 { (lo.0[i], hi.0[i]) = (lo.0[i].min(q.0[i]), hi.0[i].max(q.0[i])); }
        (lo.1, hi.1, lo.2, hi.2) = (lo.1.min(q.1), hi.1.max(q.1), lo.2.min(q.2), hi.2.max(q.2));
    }
    if hi.1 >= SKIP || hi.1 - lo.1 > 0.18 || hi.2 - lo.2 > 0.03 || (0..4).any(|i| hi.0[i] - lo.0[i] > 0.10) { return None; }
    let mut o = n[0];
    for i in 0..4 { o.0[i] = n.iter().map(|q| q.0[i]).sum::<f32>() * 0.25; }
    Some(o)
}

/// То же, но на новых процессорах — широкими командами.
fn wide(sc: &Scene, v: &View, pass: Pass, y: usize, out: &mut [Hit]) {
    #[cfg(any(target_arch = "x86_64", target_arch = "x86"))]
    {
        #[target_feature(enable = "avx2,fma,bmi2")]
        fn fast(sc: &Scene, v: &View, pass: Pass, y: usize, out: &mut [Hit]) { line(sc, v, pass, y, out) }
        if std::arch::is_x86_feature_detected!("avx2") && std::arch::is_x86_feature_detected!("fma") && std::arch::is_x86_feature_detected!("bmi2") {
            // SAFETY: наличие команд только что проверено
            return unsafe { fast(sc, v, pass, y, out) };
        }
    }
    line(sc, v, pass, y, out)
}

/// Каким точкам нужно сглаживание: их углы получают расстояние, с которого начинать луч.
/// Угол общий для четырёх точек, поэтому на контур уходит втрое меньше лучей, чем по четыре на каждую точку.
fn edges(body: &[Hit], w: usize, h: usize, need: &mut Vec<f32>) {
    need.clear();
    need.resize((w + 1) * (h + 1), SKIP);
    for y in 0..h {
        for x in 0..w {
            let i = y * w + x;
            let (c, t, key) = body[i];
            let (mut diff, mut lo, mut hi, mut paint) = (0.0f32, t, t, 0.0f32);
            for (ok, j) in [(x > 0, i.wrapping_sub(1)), (x + 1 < w, i + 1), (y > 0, i.wrapping_sub(w)), (y + 1 < h, i + w)] {
                if !ok { continue; }
                let (e, u, z) = body[j];
                if u >= SKIP && t >= SKIP { continue; }
                for k in 0..4 { diff = diff.max((c[k] - e[k]).abs()); }
                (lo, hi) = (lo.min(u), hi.max(u));
                paint = paint.max((key - z).abs());
            }
            // поверхность вокруг ровная (глаз, рот) — луч начинает у самой поверхности
            let flat = hi - lo < 0.3;
            // ни контура, ни рисунка — только тень на круглом боку: она и так гладкая
            let smooth = flat && paint < 0.04;
            if diff < if smooth { 0.30 } else if flat { 0.10 } else { 0.07 } { continue; }
            let near = (lo - if flat { 0.12 } else { 0.40 }).max(0.0);
            let k = y * (w + 1) + x;
            for j in [k, k + 1, k + w + 1, k + w + 2] { need[j] = need[j].min(near); }
        }
    }
}

pub fn draw(out: &mut [u32], w: usize, h: usize, p: &Pose, bits: &[Bit]) -> bool {
    if !ok(p) { return false; }
    thread_local! { static WORK: std::cell::RefCell<Work> = const { std::cell::RefCell::new(Work { body: Vec::new(), coarse: Vec::new(), corner: Vec::new(), need: Vec::new(), px: Vec::new() }) }; }
    // рабочие буферы остаются между кадрами: выделять и обнулять их заново — лишняя работа
    WORK.with(|k| paint(&mut k.borrow_mut(), out, w, h, p, bits));
    true
}

struct Work { body: Vec<Hit>, coarse: Vec<Hit>, corner: Vec<Hit>, need: Vec<f32>, px: Vec<[f32; 4]> }

fn paint(work: &mut Work, out: &mut [u32], w: usize, h: usize, p: &Pose, bits: &[Bit]) {
    let sc = build(p);
    let Work { body, coarse, corner, need, px } = work;
    body.clear();
    body.resize(w * h, MISS);
    px.clear();
    px.resize(w * h, [0.0; 4]);
    let at = |x: f32, y: f32| ((x - p.cx) * sc.px, (p.cy - y) * sc.px);
    // большая картинка — в несколько потоков, маленькая (остров) быстрее в одном
    let jobs = if w * h > 24_000 { std::thread::available_parallelism().map_or(1, |n| n.get()).clamp(1, 4) } else { 1 };
    let view = View { w, cx: p.cx, cy: p.cy };
    if p.scale > 40.0 {
        // крупный персонаж — в основном гладкие бока: считаем каждую четвёртую точку, остальные — где есть что различать
        let (cw, ch) = (w.div_ceil(2), h.div_ceil(2));
        coarse.clear();
        coarse.resize(cw * ch, MISS);
        rows(coarse, cw, ch, jobs, |y, line| wide(&sc, &view, Pass::Coarse, y, line));
        rows(body, w, h, jobs, |y, line| wide(&sc, &view, Pass::Fill(coarse, cw), y, line));
    } else {
        rows(body, w, h, jobs, |y, line| wide(&sc, &view, Pass::Middle, y, line));
    }
    // края и мелкие детали — ещё и через углы точек
    edges(body, w, h, need);
    corner.clear();
    corner.resize((w + 1) * (h + 1), MISS);
    rows(corner, w + 1, h + 1, jobs, |y, line| wide(&sc, &view, Pass::Corner(need), y, line));
    for (i, o) in body.iter_mut().enumerate() {
        let k = i / w * (w + 1) + i % w;
        let j = [k, k + 1, k + w + 1, k + w + 2];
        if j.iter().any(|&j| need[j] >= SKIP) { continue; }
        for c in 0..4 { o.0[c] = o.0[c] * MID + j.iter().map(|&j| corner[j].0[c]).sum::<f32>() * ((1.0 - MID) * 0.25); }
    }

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
    for b in bits.iter().filter(|b| b.z < 0.0) { bit(px, w, h, p, b); }
    for (d, (s, ..)) in px.iter_mut().zip(&*body) {
        if s[3] <= 0.0 { continue; }
        let k = 1.0 - s[3];
        for i in 0..4 { d[i] = s[i] + d[i] * k; }
    }
    for b in bits.iter().filter(|b| b.z >= 0.0) { bit(px, w, h, p, b); }
    for (o, c) in out.iter_mut().zip(&*px) {
        if c[3] <= 0.0 { *o = 0; continue; }
        let q = |v: f32| (v * 255.0 + 0.5).clamp(0.0, 255.0) as u32;
        let a = q(c[3]);
        *o = a << 24 | q(c[2]).min(a) << 16 | q(c[1]).min(a) << 8 | q(c[0]).min(a);
    }
}

/// Нарисуется ли поза `b` так же, как уже нарисованная `a` — с точностью до десятой доли точки.
/// В покое персонаж дышит медленно, и половина кадров на маленькой картинке не отличается ничем.
pub fn same(a: &Pose, b: &Pose) -> bool {
    if !ok(a) || !ok(b) { return false; }
    let ints = |p: &Pose| [p.skin, p.hat, p.glasses, p.prop, p.eye_l, p.eye_r, p.tint as i32, p.accent as i32, p.pattern, p.tint2 as i32, p.neck, p.mat];
    if ints(a) != ints(b) || (a.scale, a.cx, a.cy) != (b.scale, b.cx, b.cy) { return false; }
    // спираль в глазах крутится всегда, подол призрака колышется
    if b.eye_l == 5 || b.eye_r == 5 { return false; }
    if b.pattern == 5 && (a.time - b.time).abs() > 0.12 { return false; }
    // маленький в покое шевелит хвостом на сотые доли точки: такие сдвиги глаз не ловит
    let eps = if b.scale < SMALL { 0.22 } else { 0.10 } / b.scale;
    if b.skin == skin::GHOST && (a.time - b.time).abs() * 0.12 > eps { return false; }
    let face = |p: &Pose| [p.look_x * 0.06, p.look_y * 0.06, p.open_l * 0.2, p.open_r * 0.2, p.eye * 0.2, p.lid * 0.3, p.lid_ang * 0.15, p.lower * 0.25, p.brow_y * 0.12, p.brow_l * 0.12,
        p.brow_r * 0.12, p.mouth_w, p.mouth_c * 0.06, p.mouth_o * 0.3, p.mouth_wave * 0.035, p.mouth_x * 0.1];
    if face(a).iter().zip(face(b)).any(|(x, y)| (x - y).abs() > eps) { return false; }
    let tone = |p: &Pose| [p.alpha, p.glow, p.brow, p.tongue, p.teeth, p.blush, p.shadow];
    if tone(a).iter().zip(tone(b)).any(|(x, y)| (x - y).abs() > 0.02) { return false; }
    let (a, b) = (build(a), build(b));
    let far = |p: V, q: V, k: f32| ((p.0 - q.0).abs().max((p.1 - q.1).abs()) * k > eps) || (p.2 - q.2).abs() * k > eps * 4.0;
    let turn = |s: &Scene, v: V| s.r[0] * (v.0 * s.s.0) + s.r[1] * (v.1 * s.s.1) + s.r[2] * (v.2 * s.s.2);
    a.parts.len() == b.parts.len() && a.parts.iter().zip(&b.parts).all(|(p, q)| {
        p.kind == q.kind && !far(p.wc, q.wc, 1.0) && (p.br - q.br).abs() < eps
            && !far(turn(&a, p.ax), turn(&b, q.ax), q.br) && !far(turn(&a, p.ay), turn(&b, q.ay), q.br) && !far(turn(&a, p.az), turn(&b, q.az), q.br)
    })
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
        for sk in 0..25 {
            for hat in 0..19 {
                let p = Pose { skin: sk, hat, prop: (hat + sk * 3) % 23 + 1, glasses: hat % 6, pattern: hat % 9, tint2: 0x402060, neck: hat % 5, eye_l: hat % 10, eye_r: hat % 10, scarf: 1.0, ..pose(34.0) };
                assert!(build(&p).parts.len() <= MAX, "skin {sk} hat {hat}: {} parts", build(&p).parts.len());
                assert!(draw(&mut px, w, h, &p, &[]));
                let solid = px.iter().filter(|v| *v >> 24 > 200).count();
                assert!(solid > 400, "skin {sk} hat {hat}: {solid}");
                // умноженная прозрачность: цвет не ярче альфы
                assert!(px.iter().all(|v| { let a = v >> 24; (v >> 16 & 255) <= a && (v >> 8 & 255) <= a && (v & 255) <= a }));
            }
        }
    }

    /// Почти та же поза — та же картинка; заметный сдвиг, другое лицо или спираль в глазах — уже нет.
    #[test]
    fn still_pose_is_recognised() {
        let a = pose(34.0);
        assert!(same(&a, &a));
        assert!(same(&a, &Pose { squash: 1.002, roll: 0.002, look_x: 0.02, ..a }));
        for b in [Pose { x: 0.02, ..a }, Pose { roll: 0.05, ..a }, Pose { open_l: 0.8, ..a }, Pose { hat: 3, ..a }, Pose { skin: 2, ..a }, Pose { ly: -0.2, ..a }, Pose { scale: 18.0, ..a },
            Pose { tint: 1, ..a }, Pose { blush: 0.1, ..a }, Pose { x: f32::NAN, ..a }] {
            assert!(!same(&a, &b));
        }
        let spin = Pose { eye_l: 5, eye_r: 5, ..a };
        assert!(!same(&spin, &spin));
        let hat = Pose { hat: 13, ..a };
        assert!((1..14).any(|k| !same(&Pose { hat: k, ..hat }, &Pose { hat: k, time: 0.4, ..hat })));
        // пропущенный кадр и правда не отличим на глаз
        let (mut p, mut q) = (vec![0u32; 60 * 66], vec![0u32; 60 * 66]);
        let b = Pose { squash: 1.002, roll: 0.002, ..a };
        assert!(draw(&mut p, 60, 66, &a, &[]) && draw(&mut q, 60, 66, &b, &[]));
        let far = p.iter().zip(&q).filter(|(x, y)| (0..4).any(|s| ((**x >> (s * 8) & 255) as i32 - (**y >> (s * 8) & 255) as i32).abs() > 40)).count();
        assert!(far < 12, "{far}");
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
            let view = View { w, cx: p.cx, cy: p.cy };
            let mut ln = vec![MISS; w];
            let one = best(5, &mut || { (rays, steps) = (0, 0.0); for y in 0..h { ln.fill(MISS); wide(&sc, &view, Pass::Middle, y, &mut ln); for r in &ln { if r.1 < 1e8 { rays += 1; } steps += r.0[0]; } } });
            let mut sm = vec![0u32; 66 * 57];
            let little = best(60, &mut || { draw(&mut sm, 66, 57, &Pose { scale: 16.5, cx: 33.0, cy: 36.3, ..p }, &[]); });
            println!("skin {sk}: island {little:?}, frame {all:?}, one thread without smoothing {one:?}, hits {rays}, per hit {:?}", one / rays.max(1));
        }
    }

    /// Снимок для глаз: cargo test sheet -- --ignored; NI_SHEET — куда положить BMP.
    #[test]
    #[ignore]
    fn sheet() {
        let (s, w, h) = (190.0f32, 250usize, 270usize);
        let mut all = vec![0xFF101014u32; w * 5 * h * 4];
        let mode = std::env::var("NI_MODE").unwrap_or_default();
        for i in 0..20usize {
            let mut p = Pose { skin: (i % 10) as i32, shadow: 1.0, ..pose(s) };
            p.cx = w as f32 * 0.5;
            p.cy = h as f32 * 0.62;
            if i >= 10 {
                p = Pose { hat: i as i32 - 9, prop: i as i32 - 9, yaw: 0.35, mouth_o: 0.6, tongue: 1.0, blush: 0.8, eye_l: (i % 10) as i32, eye_r: (i % 10) as i32, brow: 1.0, brow_l: 0.3, brow_r: 0.3, ..p };
            }
            if mode == "old" { p = Pose { skin: if i < 15 { i as i32 } else { [1, 3, 5, 7, 8][i - 15] }, yaw: if i < 15 { 0.0 } else { 0.6 }, eye_l: 0, eye_r: 0, hat: 0, prop: 0, ..p }; }
            if mode == "new" { p = Pose { skin: 15 + (i % 10) as i32, yaw: if i < 10 { 0.0 } else { 0.55 }, wing: 0.2, blush: 0.5, eye_l: 0, eye_r: 0, hat: 0, prop: 0, ..p }; }
            if mode == "wear" {
                let i = i as i32;
                p = match i {
                    0..5 => Pose { skin: 10 + i, ..p },
                    5..10 => Pose { skin: 10 + i - 5, hat: 9 + i, yaw: 0.4, pitch: -0.1, glasses: i - 4, ..p },
                    10..18 => Pose { skin: [0, 1, 4, 7, 11, 0, 1, 11][i as usize - 10], pattern: i - 9, tint2: 0x3A2A6A, yaw: if i % 2 == 0 { 0.5 } else { 0.0 }, neck: i % 5, ..p },
                    _ => Pose { skin: 1, pattern: 1, tint2: 0x3A2A6A, yaw: if i == 18 { 3.0 } else { -0.7 }, neck: 4, ..p },
                };
            }
            if let Ok(m) = std::env::var("NI_MAT") { p.mat = m.parse().unwrap_or(0); }
            p.tint = [0x7AB8FF, 0xFFB057, 0xC9B8FF, 0x8FA3C8, 0xFFC4DC, 0x8CE0A0, 0xFF8A3C, 0x66D17A, 0x4A6FA5, 0xA8E05F][i % 10];
            if mode == "old" { p.tint = [0x7AB8FF, 0xFFB057, 0xC9B8FF, 0x8FA3C8, 0xFFC4DC, 0xB8C4D8, 0xFF8A3C, 0x66D17A, 0x5A82C0, 0xA8E05F, 0x7ED957, 0xC98F5A, 0xC6A4FF, 0xFFB0C4, 0xB98F6A, 0xFFB057, 0x8FA3C8, 0xB8C4D8, 0x66D17A, 0x5A82C0][i]; }
            if mode == "new" { p.tint = [0xE8A45C, 0xA9B4C4, 0xF2E9DC, 0x6CC58A, 0xE58AC6, 0xF0B06A, 0xB07C4F, 0xFFC83A, 0xFFDD55, 0x9AA3AE][i % 10]; }
            let mut px = vec![0u32; w * h];
            let bits: Vec<Bit> = (0..15).map(|k| Bit { kind: k, color: 0xFFC83A, x: (k % 5) as f32 * 0.5 - 1.0, y: 1.3 - (k / 5) as f32 * 0.3, z: 1.0, size: 0.1, rot: 0.0, alpha: 1.0 }).collect();
            let t = std::time::Instant::now();
            assert!(draw(&mut px, w, h, &p, if i == 0 { &bits } else { &[] }));
            let big = t.elapsed();
            let mut sm = vec![0u32; 56 * 60];
            let best = (0..30).map(|_| { let t = std::time::Instant::now(); draw(&mut sm, 56, 60, &Pose { scale: 16.5, cx: 28.0, cy: 36.0, ..p }, &[]); t.elapsed() }).min().unwrap();
            // насколько маленькая картинка далека от идеальной (та же, нарисованная в 8 раз крупнее и сжатая)
            let mut huge = vec![0u32; 448 * 480];
            draw(&mut sm, 56, 60, &Pose { scale: 16.5, cx: 28.0, cy: 36.0, ..p }, &[]);
            draw(&mut huge, 448, 480, &Pose { scale: 132.0, cx: 224.0, cy: 288.0, ..p }, &[]);
            let (mut err, mut worst) = (0.0f32, 0.0f32);
            for y in 0..60 { for x in 0..56 { for s in [0, 8, 16, 24] {
                let sum: u32 = (0..64).map(|k| huge[(y * 8 + k / 8) * 448 + x * 8 + k % 8] >> s & 255).sum();
                let e = (sum as f32 / 64.0 - (sm[y * 56 + x] >> s & 255) as f32).abs();
                err += e * e;
                worst = worst.max(e);
            } } }
            println!("{i}: {big:?}  small {best:?}  error {:.2} worst {worst:.0}", (err / (56.0 * 60.0 * 4.0)).sqrt());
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
