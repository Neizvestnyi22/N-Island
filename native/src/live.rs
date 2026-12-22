//! Живые элементы страниц: сосуд с водой, светящийся циферблат, волны сигнала, глобус и шар ИИ.
//! Каждый — функция от точки и времени, поэтому ничего не хранит между кадрами и не копит память.

use std::f32::consts::{PI, TAU};

#[derive(Clone, Copy)]
#[repr(C)]
pub struct Live {
    /// 0 — вода, 1 — циферблат, 2 — волны, 3 — глобус, 4 — шар.
    pub kind: i32,
    pub color: u32,
    pub color2: u32,
    pub time: f32,
    /// Главное значение 0…1: уровень, ход времени, сила сигнала.
    pub value: f32,
    /// Насколько живо: 0 — покой, 1 — идёт отсчёт, звук, соединение.
    pub energy: f32,
    /// Наклон воды от толчка или громкость для шара.
    pub push: f32,
    /// Скругление сосуда в точках; для воды 999 — круглый.
    pub radius: f32,
    /// Точек на условную единицу.
    pub dpi: f32,
}

type C = [f32; 3];
/// Умноженный цвет и прозрачность.
type P = [f32; 4];

fn hex(v: u32) -> C { [(v >> 16 & 255) as f32 / 255.0, (v >> 8 & 255) as f32 / 255.0, (v & 255) as f32 / 255.0] }
fn mix(a: C, b: C, k: f32) -> C { std::array::from_fn(|i| a[i] + (b[i] - a[i]) * k) }
fn step(a: f32, b: f32, v: f32) -> f32 {
    let t = ((v - a) / (b - a)).clamp(0.0, 1.0);
    t * t * (3.0 - 2.0 * t)
}
fn hash(x: i32, y: i32) -> f32 {
    let mut h = (x.wrapping_mul(374_761_393) ^ y.wrapping_mul(668_265_263)) as u32;
    h = (h ^ (h >> 13)).wrapping_mul(1_274_126_177);
    ((h ^ (h >> 16)) & 0xFFFF) as f32 / 65_535.0
}
/// Целая часть вниз. `f32::floor` без SSE4.1 — вызов функции, а шум зовёт её миллионы раз.
#[inline(always)]
fn whole(v: f32) -> i32 {
    let i = v as i32;
    i - ((i as f32) > v) as i32
}
fn noise(x: f32, y: f32) -> f32 {
    let (i, j) = (whole(x), whole(y));
    let f = |v: f32| v * v * (3.0 - 2.0 * v);
    let (u, v) = (f(x - i as f32), f(y - j as f32));
    let top = hash(i, j) + (hash(i + 1, j) - hash(i, j)) * u;
    let low = hash(i, j + 1) + (hash(i + 1, j + 1) - hash(i, j + 1)) * u;
    top + (low - top) * v
}
/// Цвет `c` с плотностью `a` поверх того, что уже есть.
fn over(d: &mut P, c: C, a: f32) {
    let a = a.clamp(0.0, 1.0);
    for i in 0..3 { d[i] = d[i] * (1.0 - a) + c[i] * a; }
    d[3] = d[3] * (1.0 - a) + a;
}
/// Свет: добавляет яркость, почти не закрывая то, что под ним.
fn glow(d: &mut P, c: C, a: f32) {
    let a = a.max(0.0);
    for i in 0..3 { d[i] += c[i] * a; }
    d[3] = (d[3] + a * 0.6).min(1.0);
}
const WHITE: C = [1.0, 1.0, 1.0];

pub fn ok(l: &Live) -> bool {
    [l.time, l.value, l.energy, l.push, l.radius, l.dpi].iter().all(|v| v.is_finite() && v.abs() < 1e5) && l.dpi > 0.1 && (0..=4).contains(&l.kind)
}

pub fn draw(px: &mut [u32], w: usize, h: usize, l: &Live) {
    let (fw, fh) = (w as f32, h as f32);
    let l = Live { value: l.value.clamp(0.0, 1.0), energy: l.energy.clamp(0.0, 1.0), ..*l };
    let bits = Bits::of(&l, fw, fh);
    // мелочь, до которой от этой строки далеко, точкам проверять незачем
    let mut bits = bits;
    let all = std::mem::take(&mut bits.list);
    let mut near = bits;
    for (y, row) in px.chunks_exact_mut(w).take(h).enumerate() {
        let far = if l.kind == 3 { 3.0 * l.dpi } else { 9.0 * l.dpi };
        near.list.clear();
        near.list.extend(all.iter().filter(|b| (b[1] - y as f32 - 0.5).abs() < far));
        for (x, out) in row.iter_mut().enumerate() {
            let (fx, fy) = (x as f32 + 0.5, y as f32 + 0.5);
            let mut d: P = [0.0; 4];
            match l.kind {
                0 => water(&mut d, &l, &near, fx, fy, fw, fh),
                1 => dial(&mut d, &l, &near, fx, fy, fw, fh),
                2 => waves(&mut d, &l, fx, fy, fw, fh),
                3 => globe(&mut d, &l, &near, fx, fy, fw, fh),
                _ => orb(&mut d, &l, fx, fy, fw, fh),
            }
            let a = d[3].clamp(0.0, 1.0);
            let b = |v: f32| (v.clamp(0.0, a) * 255.0 + 0.5) as u32;
            *out = ((a * 255.0 + 0.5) as u32) << 24 | b(d[0]) << 16 | b(d[1]) << 8 | b(d[2]);
        }
    }
}

/// Мелочь, которая одна на весь кадр: пузырьки, искры, дуги.
/// `cols` — высота ближней и дальней волны по столбцам, `soft` — мягкий рисунок на сетке `CELL`: считать их в каждой точке дорого.
struct Bits { list: Vec<[f32; 4]>, cols: Vec<(f32, f32)>, soft: Vec<f32>, gw: usize }

const CELL: f32 = 3.0;

impl Bits {
    /// Мягкий рисунок в точке.
    fn soft(&self, x: f32, y: f32) -> f32 {
        let (gx, gy) = (x / CELL, y / CELL);
        let (ix, iy) = (gx as usize, gy as usize);
        let (u, t) = (gx - ix as f32, gy - iy as f32);
        let i = iy * self.gw + ix;
        let a = self.soft[i] * (1.0 - u) + self.soft[i + 1] * u;
        let b = self.soft[i + self.gw] * (1.0 - u) + self.soft[i + self.gw + 1] * u;
        a + (b - a) * t
    }
}

impl Bits {
    fn of(l: &Live, w: f32, h: f32) -> Bits {
        let u = l.dpi;
        let mut list = Vec::new();
        match l.kind {
            0 => for i in 0..(5.0 + l.energy * 12.0) as i32 {
                // пузырёк растёт и покачивается, пока всплывает
                let life = 2.6 + hash(i, 1) * 3.0;
                let k = (l.time / life + hash(i, 2)).fract();
                let lap = (l.time / life + hash(i, 2)).floor() as i32;
                let top = h * (1.0 - l.value);
                let y = h - (h - top) * k * 1.02;
                if y < top + 2.0 * u { continue; }
                list.push([w * (0.15 + 0.7 * hash(i, 3 + lap % 50)) + (l.time * 2.2 + i as f32).sin() * 2.0 * u, y, (0.8 + 1.9 * hash(i, 5)) * u * (0.6 + 0.4 * k), 0.55]);
            },
            1 if l.energy > 0.02 && l.value > 0.002 => {
                // искры срываются с головы дуги и гаснут
                let (cx, cy) = (w / 2.0, h / 2.0);
                let r = w.min(h) / 2.0 - 9.0 * u;
                for i in 0..16 {
                    let life = 0.9 + hash(i, 1) * 0.9;
                    let k = (l.time / life + hash(i, 2)).fract();
                    let lap = (l.time / life + hash(i, 2)).floor() as i32 % 97;
                    let a = l.value * TAU - PI / 2.0 - k * (0.10 + 0.35 * hash(i, 4 + lap));
                    let q = r + (hash(i, 9 + lap) - 0.5) * 17.0 * u * k;
                    list.push([cx + a.cos() * q, cy + a.sin() * q, (0.8 + 0.9 * hash(i, 6)) * u * (1.0 - k * 0.5), (1.0 - k * k) * l.energy]);
                }
            }
            3 if l.energy > 0.02 => {
                // дуги связи над шаром: точки большого круга, приподнятые к середине, по ним бежит импульс
                let r = w.min(h) / 2.0 - 7.0 * u;
                let turn = l.time * spin(l.energy);
                for i in 0..7 {
                    let (la, lo) = ((hash(i, 1) - 0.4) * 1.6, i as f32 / 7.0 * TAU + hash(i, 2) - turn);
                    let (long, rise) = (0.9 + hash(i, 3) * 0.8, (hash(i, 6) - 0.5) * 1.1);
                    let run = (l.time * (0.28 + 0.14 * hash(i, 4)) + hash(i, 5)).fract() * 1.3 - 0.15;
                    for k in 0..46 {
                        let k = k as f32 / 45.0;
                        let (a, o) = (la + (k - 0.5) * rise, lo + (k - 0.5) * long);
                        let up = 1.0 + 0.16 * (k * PI).sin();
                        let (vx, vy, vz) = (a.cos() * o.sin() * up, a.sin() * up, a.cos() * o.cos() * up);
                        let (vy, vz) = (vy * TILT.cos() + vz * TILT.sin(), vz * TILT.cos() - vy * TILT.sin());
                        if vz < 0.05 { continue; }
                        let near = (1.0 - (k - run).abs() * 6.0).max(0.0);
                        list.push([w / 2.0 + vx * r, h / 2.0 - vy * r, (0.55 + 0.75 * near) * u, (0.10 + 0.70 * near) * l.energy * (vz * 3.0).min(1.0)]);
                    }
                }
            }
            _ => {}
        }
        let (gw, gh) = ((w / CELL) as usize + 3, (h / CELL) as usize + 3);
        let grid = |f: &dyn Fn(f32, f32) -> f32| (0..gw * gh).map(|i| f((i % gw) as f32 * CELL, (i / gw) as f32 * CELL)).collect::<Vec<_>>();
        let (cols, soft) = match l.kind {
            0 => {
                let amp = (1.3 + 3.2 * l.energy + l.push.abs() * 2.0) * u * step(0.0, 0.05, l.value) * step(1.0, 0.94, l.value);
                let line = |n: f32, ph: f32, k: f32| h * (1.0 - l.value) + n * l.push * h * 0.26 * k + ((n * 7.0 + l.time * 1.9 + ph).sin() * 0.62 + (n * 12.5 - l.time * 2.7 + ph * 1.7).sin() * 0.38) * amp * k;
                let cols = (0..w as usize).map(|x| { let n = (x as f32 + 0.5) / w - 0.5; (line(n, 0.0, 1.0), line(n, 2.4, -0.8) - 1.2 * u) }).collect();
                // блики солнца на дне: разность двух шумов, светлая там, где они сходятся
                (cols, grid(&|x, y| {
                    let (cx, cy) = (x / (15.0 * u), y / (11.0 * u));
                    noise(cx + l.time * 0.35, cy - l.time * 0.20) - noise(cx - l.time * 0.28 + 9.0, cy + l.time * 0.24)
                }))
            }
            1 => {
                let (big, t) = (w.min(h) / 2.0, l.time * (0.10 + 0.16 * l.energy));
                (Vec::new(), grid(&|x, y| {
                    let (nx, ny) = ((x - w / 2.0) / big, (y - h / 2.0) / big);
                    noise(nx * 1.9 + t * 2.0, ny * 1.9 - t) * 0.6 + noise(nx * 3.4 - t, ny * 3.4 + t * 1.6 + 7.0) * 0.4
                }))
            }
            _ => (Vec::new(), Vec::new()),
        };
        Bits { list, cols, soft, gw }
    }
}

fn water(d: &mut P, l: &Live, bits: &Bits, x: f32, y: f32, w: f32, h: f32) {
    let u = l.dpi;
    // сосуд: прямоугольник со скруглением или круг
    let r = l.radius.min(w.min(h) / 2.0 - u);
    let (qx, qy) = ((x - w / 2.0).abs() - (w / 2.0 - u - r), (y - h / 2.0).abs() - (h / 2.0 - u - r));
    let e = (qx.max(0.0).powi(2) + qy.max(0.0).powi(2)).sqrt() + qx.max(qy).min(0.0) - r;
    let inside = (0.5 - e).clamp(0.0, 1.0);
    if inside <= 0.0 { return; }
    // стекло пустого сосуда
    over(d, WHITE, inside * (0.045 + 0.10 * step(-7.0 * u, 0.0, e)));
    let (light, deep) = (hex(l.color), hex(l.color2));
    let (front, back) = bits.cols[x as usize];
    if l.value > 0.003 {
        // дальняя стенка волны видна сквозь ближнюю
        let b = (y - back + 0.5).clamp(0.0, 1.0);
        over(d, mix(light, WHITE, 0.25), b * inside * 0.42);
        let f = (y - front + 0.5).clamp(0.0, 1.0);
        if f > 0.0 {
            let depth = ((y - front) / (h * 0.85)).clamp(0.0, 1.0);
            let mut c = mix(light, deep, depth.powf(0.8));
            let net = 1.0 - bits.soft(x, y).abs() * 5.0;
            c = mix(c, mix(light, WHITE, 0.55), net.max(0.0).powi(2) * 0.34 * (1.0 - depth * 0.6));
            // пузырьки: светлый ободок и блик
            for q in &bits.list {
                let (dx, dy) = (x - q[0], y - q[1]);
                if dx.abs() > q[2] + u || dy.abs() > q[2] + u { continue; }
                let t = (dx * dx + dy * dy).sqrt();
                let ring = (1.0 - (t - q[2]).abs() / u).max(0.0) * 0.7 + (1.0 - ((dx + q[2] * 0.35).hypot(dy + q[2] * 0.35)) / (q[2] * 0.4)).max(0.0);
                c = mix(c, WHITE, (ring * q[3]).min(0.85));
            }
            over(d, c, f * inside * 0.93);
            // поверхность: яркая кромка и мягкое свечение под ней
            glow(d, WHITE, inside * (1.0 - (y - front - 0.6 * u).abs() / (0.9 * u)).max(0.0) * 0.50);
            glow(d, light, inside * f * (-(y - front) / (6.0 * u)).exp() * 0.22);
        }
    }
    // само стекло: тёмный край внутри, блик слева, полоска справа, кромка
    over(d, [0.0, 0.0, 0.0], inside * step(-9.0 * u, 0.0, e) * 0.16);
    let left = (1.0 - ((x - w * 0.17) / (w * 0.055)).abs()).max(0.0) * step(h * 0.08, h * 0.22, y) * step(h * 0.80, h * 0.45, y);
    glow(d, WHITE, inside * left * 0.20);
    let right = (1.0 - ((x - w * 0.87) / (w * 0.02)).abs()).max(0.0) * step(h * 0.30, h * 0.5, y) * step(h * 0.9, h * 0.7, y);
    glow(d, WHITE, inside * right * 0.16);
    let rim = (1.0 - (e + 0.8 * u).abs() / (0.8 * u)).max(0.0);
    glow(d, WHITE, inside * rim * (0.20 + 0.26 * step(0.2, -0.5, y / h - 0.5)));
}

fn dial(d: &mut P, l: &Live, bits: &Bits, x: f32, y: f32, w: f32, h: f32) {
    let u = l.dpi;
    let (cx, cy) = (x - w / 2.0, y - h / 2.0);
    let big = w.min(h) / 2.0;
    let (r, thick) = (big - 9.0 * u, 3.6 * u);
    let q = (cx * cx + cy * cy).sqrt();
    let (c1, c2) = (hex(l.color), hex(l.color2));
    let ang = (cy.atan2(cx) + PI / 2.0).rem_euclid(TAU);
    let k = ang / TAU;
    // внутри — медленное сияние
    if q < r {
        let (nx, ny) = (cx / big, cy / big);
        let t = l.time * (0.10 + 0.16 * l.energy);
        let v = step(0.25, 0.85, bits.soft(x, y)) * (1.0 - (q / r).powi(2)) * (0.16 + 0.26 * l.energy);
        over(d, mix(c1, c2, noise(nx * 1.4 + 3.0, ny * 1.4 + t)), v);
        // шестьдесят делений, пройденные ярче
        let s = (k * 60.0 + 0.5).floor();
        let a = s / 60.0 * TAU - PI / 2.0;
        let major = s as i32 % 5 == 0;
        let along = cx * a.cos() + cy * a.sin();
        let aside = (-cx * a.sin() + cy * a.cos()).abs();
        let (from, to) = (r - if major { 13.0 } else { 10.5 } * u, r - 7.5 * u);
        let on = (0.75 * u - aside + 0.5).clamp(0.0, 1.0) * (along - from + 0.5).clamp(0.0, 1.0) * (to - along + 0.5).clamp(0.0, 1.0);
        let done = s / 60.0 <= l.value && l.value > 0.0;
        over(d, if done { mix(c1, WHITE, 0.35) } else { WHITE }, on * if done { 0.85 } else if major { 0.34 } else { 0.18 });
    }
    // жёлоб
    let e = (q - r).abs() - thick;
    let ring = (0.5 - e).clamp(0.0, 1.0);
    over(d, WHITE, ring * 0.13);
    over(d, [0.0; 3], ring * step(0.0, thick, r - q) * 0.10);
    if l.value > 0.0015 {
        // дуга с круглыми концами: расстояние до ближайшей точки дуги
        let end = l.value * TAU;
        let near = |a: f32| { let a = a - PI / 2.0; ((cx - a.cos() * r).powi(2) + (cy - a.sin() * r).powi(2)).sqrt() };
        let t = if ang <= end { (q - r).abs() } else { near(0.0).min(near(end)) };
        let col = mix(c1, c2, if k > l.value + (1.0 - l.value) * 0.5 { 0.0 } else { (k / l.value).min(1.0) });
        let a = (thick + 0.5 - t).clamp(0.0, 1.0);
        // объём трубки и бегущий по ней свет
        let tube = 1.0 - (t / thick).min(1.0).powi(2);
        let run = ((k * 5.0 - l.time * 0.45).fract() - 0.5).abs() * 2.0;
        let body = mix(col, WHITE, 0.16 * tube + 0.24 * step(0.70, 1.0, run) * l.energy);
        glow(d, col, (-(t - thick).max(0.0) / (3.6 * u)).exp() * (0.16 + 0.22 * l.energy) * (1.0 - a));
        over(d, body, a);
        // голова дуги светится
        let head = near(end);
        glow(d, mix(c2, WHITE, 0.4), (-head / (4.0 * u)).exp() * (0.35 + 0.45 * l.energy * (0.75 + 0.25 * (l.time * 3.1).sin())));
        over(d, WHITE, (2.0 * u - head + 0.5).clamp(0.0, 1.0) * 0.95);
        for q in &bits.list {
            let t = ((x - q[0]).powi(2) + (y - q[1]).powi(2)).sqrt();
            if t < q[2] * 4.0 { glow(d, mix(c2, WHITE, 0.45), (1.0 - t / (q[2] * 2.2)).max(0.0) * q[3] * 0.9); }
        }
    }
}

fn waves(d: &mut P, l: &Live, x: f32, y: f32, w: f32, h: f32) {
    let u = l.dpi;
    let (cx, cy) = (x - w / 2.0, y - h / 2.0);
    let big = w.min(h) / 2.0;
    let q = (cx * cx + cy * cy).sqrt();
    let (c1, c2) = (hex(l.color), hex(l.color2));
    let reach = big * (0.45 + 0.55 * l.value) - u;
    // кольца расходятся от середины и тают; чем лучше сигнал, тем дальше
    for i in 0..4 {
        let k = (l.time * (0.16 + 0.12 * l.energy) + i as f32 / 4.0).fract();
        let r = reach * k;
        let soft = (0.8 + 2.4 * k) * u;
        if q > r + soft { continue; }
        let a = (1.0 - (q - r).abs() / soft).max(0.0) * (1.0 - k).powf(1.3) * step(0.0, 0.12, k);
        glow(d, mix(c1, c2, k), a * 0.75);
        // за гребнем тянется слабый след
        if q < r && r - q < big * 0.6 { over(d, c1, (-(r - q) / (big * 0.16)).exp() * (1.0 - k) * 0.10); }
    }
    let r = big * 0.24 * (1.0 + 0.04 * (l.time * 2.4).sin() * (0.4 + l.energy));
    glow(d, c1, (-(q - r).max(0.0) / (6.0 * u)).exp() * 0.22);
    let a = (r - q + 0.5).clamp(0.0, 1.0);
    if a > 0.0 {
        // середина — стеклянная капля
        let (nx, ny) = (cx / r, cy / r);
        let up = step(0.7, -0.9, ny);
        let body = mix(mix(c1, c2, 0.5 + 0.5 * ny), WHITE, 0.10 + 0.24 * up);
        over(d, body, a * 0.92);
        let e = nx * nx + ny * ny;
        glow(d, WHITE, a * e.powi(3) * 0.30);
        glow(d, WHITE, a * (1.0 - ((nx * 1.25).powi(2) + ((ny + 0.52) * 2.6).powi(2))).max(0.0) * 0.34);
    }
}

/// Наклон оси глобуса и скорость вращения.
const TILT: f32 = 0.38;
fn spin(energy: f32) -> f32 { 0.10 + 0.16 * energy }

fn globe(d: &mut P, l: &Live, bits: &Bits, x: f32, y: f32, w: f32, h: f32) {
    let u = l.dpi;
    let big = w.min(h) / 2.0;
    let r = big - 7.0 * u;
    let (nx, ny) = ((x - w / 2.0) / r, (h / 2.0 - y) / r);
    let q2 = nx * nx + ny * ny;
    let q = q2.sqrt();
    let (c1, c2) = (hex(l.color), hex(l.color2));
    // атмосфера
    if q > 0.98 { glow(d, c1, (-(q - 1.0).max(0.0) * r / (3.4 * u)).exp() * (0.10 + 0.34 * l.energy)); }
    let inside = ((1.0 - q) * r + 0.5).clamp(0.0, 1.0);
    let turn = l.time * spin(l.energy);
    let tilt = TILT;
    if inside > 0.0 {
        let nz = (1.0 - q2).max(0.0).sqrt();
        let light = (nx * -0.45 + ny * 0.55 + nz * 0.70).max(0.0);
        over(d, mix(mix(c2, [0.0; 3], 0.62), c2, light * 0.55), inside * 0.80);
        // наклон оси и поворот
        let (yy, zz) = (ny * tilt.cos() - nz * tilt.sin(), ny * tilt.sin() + nz * tilt.cos());
        let lat = yy.clamp(-1.0, 1.0).asin();
        let lon = nx.atan2(zz) + turn;
        // суша — точками: ряды по широте, в каждом столько точек, чтобы шаг был одинаковым
        const ROWS: f32 = 26.0;
        let row = (lat / PI * ROWS).round();
        let la = row * PI / ROWS;
        let n = (la.cos() * ROWS * 2.0).round().max(1.0);
        let col = (lon / TAU * n).round();
        let lo = col / n * TAU;
        let far = ((lat - la).powi(2) + ((lon - lo) * la.cos()).powi(2)).sqrt();
        let wrap = lo.rem_euclid(TAU);
        let land = noise(wrap.cos() * la.cos() * 1.7 + 4.0, la.sin() * 1.9 + wrap.sin() * la.cos() * 1.7 + 8.0) * 0.72 + noise(wrap.cos() * 4.0 + 12.0, la.sin() * 4.0 + wrap.sin() * 3.0) * 0.28;
        let on = step(0.47, 0.54, land) * step(1.45, 1.2, la.abs());
        let size = 0.040;
        let dot = ((size - far) / (1.3 / r) + 0.5).clamp(0.0, 1.0);
        over(d, mix(c1, WHITE, 0.25 + 0.45 * light), inside * dot * on * (0.25 + 0.75 * light) * step(0.0, 0.25, nz));
        over(d, WHITE, inside * dot * (1.0 - on) * 0.07 * nz);
        // край шара ловит свет, сверху — блик
        glow(d, mix(c1, WHITE, 0.4), inside * q.powi(7) * (0.22 + 0.30 * l.energy));
        glow(d, WHITE, inside * (1.0 - ((nx + 0.36) / 0.42).powi(2) - ((ny - 0.62) / 0.20).powi(2)).max(0.0) * 0.13);
    }
    for b in &bits.list {
        let (dx, dy) = (x - b[0], y - b[1]);
        if dx.abs() > b[2] * 2.0 || dy.abs() > b[2] * 2.0 { continue; }
        glow(d, mix(c1, WHITE, 0.55), (1.0 - dx.hypot(dy) / (b[2] * 2.0)).max(0.0) * b[3]);
    }
}

fn orb(d: &mut P, l: &Live, x: f32, y: f32, w: f32, h: f32) {
    let big = w.min(h) / 2.0;
    let (cx, cy) = (x - w / 2.0, y - h / 2.0);
    let ang = cy.atan2(cx);
    let t = l.time * (0.35 + 1.1 * l.energy);
    // край дышит: чем живее, тем заметнее
    let wob = (noise(ang.cos() * 1.3 + t * 0.7 + 5.0, ang.sin() * 1.3 - t * 0.5 + 5.0) - 0.5) * (0.06 + 0.16 * l.energy + 0.18 * l.push.clamp(0.0, 1.0));
    let r = big * (0.74 + wob);
    let q = cx.hypot(cy);
    let (c1, c2) = (hex(l.color), hex(l.color2));
    let c3 = mix([c1[2], c1[0], c1[1]], WHITE, 0.25);
    glow(d, mix(c1, c2, 0.5 + 0.5 * (ang + t * 0.6).sin()), (-(q - r).max(0.0) / (big * 0.11)).exp() * (0.16 + 0.24 * l.energy) * step(big, big * 0.86, q));
    let a = (r - q + 0.5).clamp(0.0, 1.0);
    if a <= 0.0 { return; }
    let (nx, ny) = (cx / r, cy / r);
    let nz = (1.0 - nx * nx - ny * ny).max(0.0).sqrt();
    // цвета закручены: координаты шума сами сдвинуты шумом, у середины сильнее
    let (px, py) = (nx * (1.6 - nz * 0.5), ny * (1.6 - nz * 0.5));
    let (qx, qy) = (noise(px * 1.4 + t * 0.4, py * 1.4 + 3.0), noise(px * 1.4 + 8.0, py * 1.4 - t * 0.35));
    let (v1, v2) = (noise(px * 1.5 + qx * 2.6 + t * 0.2, py * 1.5 + qy * 2.6), noise(px * 1.9 - qy * 2.2 + 13.0, py * 1.9 + qx * 2.2 - t * 0.3));
    let mut c = mix(mix(c1, c2, step(0.28, 0.72, v1)), c3, step(0.52, 0.86, v2) * 0.75);
    let vein = 1.0 - ((v1 - 0.5).abs() * 9.0).min(1.0);
    c = mix(c, WHITE, vein * vein * (0.22 + 0.30 * l.energy));
    c = mix(c, [0.02, 0.02, 0.06], (1.0 - nz).powi(2) * 0.42);
    over(d, c, a * 0.96);
    glow(d, mix(c, WHITE, 0.5), a * (1.0 - nz).powi(4) * 0.55);
    glow(d, WHITE, a * (1.0 - ((nx + 0.30) / 0.44).powi(2) - ((ny + 0.56) / 0.21).powi(2)).max(0.0) * 0.38);
}

#[cfg(test)]
mod tests {
    use super::*;

    const BASE: Live = Live { kind: 0, color: 0x5AC8FF, color2: 0x1466D8, time: 7.3, value: 0.62, energy: 0.6, push: 0.0, radius: 18.0, dpi: 1.25 };

    #[test]
    fn colors_never_exceed_alpha() {
        let (w, h) = (61, 47);
        let mut px = vec![0u32; w * h];
        for i in 0..300 {
            let q = |k: i32| hash(i, k);
            let l = Live { kind: i % 5, color: i as u32 * 7919, color2: i as u32 * 104_729 & 0xFF_FFFF, time: q(1) * 5000.0, value: q(2), energy: q(3), push: q(4) * 2.0 - 1.0, radius: q(5) * 60.0, dpi: 0.8 + q(6) * 2.0 };
            assert!(ok(&l));
            draw(&mut px, w, h, &l);
            assert!(px.iter().all(|v| { let a = v >> 24; (v >> 16 & 255) <= a && (v >> 8 & 255) <= a && (v & 255) <= a }), "вид {i}");
        }
        assert!(!ok(&Live { value: f32::INFINITY, ..BASE }) && !ok(&Live { kind: 9, ..BASE }));
    }

    #[test]
    #[ignore]
    fn sheet() {
        let Ok(out) = std::env::var("NI_SHEET") else { return };
        let (w, h) = (190usize, 190usize);
        let looks = [
            BASE,
            Live { value: 0.30, push: 0.6, energy: 1.0, ..BASE },
            Live { value: 0.85, radius: 999.0, energy: 0.2, ..BASE },
            Live { value: 0.45, radius: 999.0, color: 0x6BE39A, color2: 0x138A5A, ..BASE },
            Live { kind: 1, value: 0.0, energy: 0.0, ..BASE },
            Live { kind: 1, value: 0.66, energy: 1.0, color: 0xFFB05A, color2: 0xFF4D7E, ..BASE },
            Live { kind: 1, value: 0.25, energy: 1.0, color: 0x6BE39A, color2: 0x3FC1FF, ..BASE },
            Live { kind: 1, value: 1.0, energy: 0.3, color: 0xF2F2F4, color2: 0xB9C4D6, ..BASE },
            Live { kind: 2, value: 1.0, color: 0x6BE39A, color2: 0x1FA0FF, ..BASE },
            Live { kind: 2, value: 0.3, energy: 0.1, color: 0xFFB05A, color2: 0xFF5A4D, ..BASE },
            Live { kind: 3, energy: 0.0, color: 0xC9D2DE, color2: 0x4A5568, ..BASE },
            Live { kind: 3, energy: 1.0, color: 0x6BF0B8, color2: 0x1B7A66, ..BASE },
            Live { kind: 4, energy: 0.1, color: 0x7A8BFF, color2: 0xFF7AC6, ..BASE },
            Live { kind: 4, energy: 1.0, push: 0.5, color: 0x5AC8FF, color2: 0x9B6BFF, ..BASE },
            Live { kind: 4, energy: 0.5, color: 0xFFB05A, color2: 0xFF4D7E, ..BASE },
        ];
        let (cols, gap) = (5usize, 10usize);
        let rows = looks.len().div_ceil(cols);
        let (tw, th) = (cols * (w + gap), rows * (h + gap));
        let mut all = vec![0u8; tw * th * 4];
        for v in all.chunks_exact_mut(4) { v.copy_from_slice(&0xFF16_181Cu32.to_le_bytes()); }
        for (i, l) in looks.iter().enumerate() {
            let mut px = vec![0u32; w * h];
            let t = std::time::Instant::now();
            for _ in 0..8 { draw(&mut px, w, h, l); }
            println!("{i}: {:?}", t.elapsed() / 8);
            let (ox, oy) = (i % cols * (w + gap), i / cols * (h + gap));
            for y in 0..h {
                for x in 0..w {
                    let k = ((oy + y) * tw + ox + x) * 4;
                    let v = px[y * w + x];
                    let inv = 255 - (v >> 24);
                    for c in 0..3 { all[k + c] = ((v >> (8 * c) & 255) + all[k + c] as u32 * inv / 255).min(255) as u8; }
                }
            }
        }
        let mut f = vec![b'B', b'M'];
        f.extend((54 + all.len() as u32).to_le_bytes());
        f.extend([0; 4]);
        f.extend(54u32.to_le_bytes());
        f.extend(40u32.to_le_bytes());
        f.extend((tw as i32).to_le_bytes());
        f.extend((-(th as i32)).to_le_bytes());
        f.extend(1u16.to_le_bytes());
        f.extend(32u16.to_le_bytes());
        f.extend([0; 24]);
        f.extend(all);
        std::fs::write(out, f).unwrap();
    }
}
