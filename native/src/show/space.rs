//! Объём: звёзды, рельефы, тела вращения, ленты.

use super::pen::*;
use super::{Mem, Part};
use std::f32::consts::{PI, TAU};

fn inks(g: &G, a: f32, b: f32) -> Vec<C> { (0..=64).map(|i| g.pal(a + (b - a) * i as f32 / 64.0)).collect() }
#[inline(always)]
fn ink(l: &[C], t: f32) -> C { l[(t.clamp(0.0, 1.0) * 64.0) as usize] }
type V = [f32; 3];
fn norm(v: V) -> V { let l = (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).sqrt().max(1e-6); v.map(|c| c / l) }
fn cross(a: V, b: V, c: V) -> V {
    let (u, v): (V, V) = (std::array::from_fn(|i| b[i] - a[i]), std::array::from_fn(|i| c[i] - a[i]));
    norm([u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]])
}
const LIGHT: V = [-0.42, -0.72, -0.55];
fn dot(a: V, b: V) -> f32 { a[0] * b[0] + a[1] * b[1] + a[2] * b[2] }
/// Равномерные точки на шаре.
fn ball(i: usize, n: usize) -> V {
    let y = 1.0 - 2.0 * (i as f32 + 0.5) / n as f32;
    let (r, a) = ((1.0 - y * y).sqrt(), i as f32 * 2.399_963);
    [cos(a) * r, y, sin(a) * r]
}
/// История спектра: новый кадр впереди, `rate` кадров в секунду.
fn remember(g: &G, m: &mut Mem, rate: f32, max: usize) {
    m.clock += g.dt * rate;
    while m.clock >= 1.0 { m.clock -= 1.0; m.hist.push_front(g.now()); }
    m.hist.truncate(max);
}

pub fn tunnel(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.25 + g.mid * 0.6);
    let speed = 0.26 + g.level * 0.75 + g.kick * 0.30;
    m.clock += g.dt * speed * 9.0;
    while m.clock >= 1.0 { m.clock -= 1.0; m.hist.push_front(g.now()); m.n += 1; }
    m.hist.truncate(30);
    let l = inks(g, 0.05, 1.0);
    let side = 44;
    let at = |g: &G, i: usize, row: &[f32; 64], s: usize| {
        // ближний конец трубы — старые кольца: они уже долетели
        let z = 0.10 + 3.6 * (1.0 - (i as f32 + m.clock) / 30.0).powi(2);
        let f = (s % side) as f32 / side as f32;
        let e = (f * 2.0 - 1.0).abs();
        let a = f * TAU + m.turn * 0.4 + z * 0.55;
        let r = (0.50 - G::was(row, e * 0.85) * 0.22) / z;
        let (bx, by) = (sin(m.turn * 0.8 + z * 0.9) * 0.14 * z.min(1.6), cos(m.turn * 0.6 + z * 0.8) * 0.09 * z.min(1.6));
        (g.cx + (cos(a) * r + bx) * g.m, g.cy + (sin(a) * r + by) * g.m, z)
    };
    let hist = std::mem::take(&mut m.hist);
    for (i, row) in hist.iter().enumerate() {
        let pts: Vec<(f32, f32)> = (0..side).map(|s| { let p = at(g, i, row, s); (p.0, p.1) }).collect();
        let z = at(g, i, row, 0).2;
        let near = (1.0 - z / 3.8).clamp(0.0, 1.0).powf(1.4);
        let loud = row[3].max(row[6]);
        let strong = (m.n - i as i32) % 5 == 0;
        g.trace(&pts, true, (0.35 + near * 1.1 + if strong { 0.6 * near } else { 0.0 }) * g.u, |t| dim(ink(&l, near * 0.55 + (t * 2.0 - 1.0).abs() * 0.4), (0.06 + near * 0.55) * (0.45 + loud) * if strong { 1.7 } else { 1.0 }));
        if let Some(next) = hist.get(i + 1) {
            for s in (0..side).step_by(4) {
                let (p, q) = (at(g, i, row, s), at(g, i + 1, next, s));
                g.line(p.0, p.1, q.0, q.1, (0.3 + near * 0.4) * g.u, ink(&l, near * 0.6 + 0.2), 0.05 + near * 0.30);
            }
        }
    }
    m.hist = hist;
    let c = ink(&l, 0.95);
    let (bx, by) = (g.cx + sin(m.turn * 0.8 + 3.3) * 0.16 * g.m, g.cy + cos(m.turn * 0.6 + 2.9) * 0.11 * g.m);
    g.glow(bx, by, g.m * (0.09 + g.bass * 0.10), c, 0.35 + g.bass * 0.9);
}

fn flight(g: &mut G, m: &mut Mem, n: usize, speed: f32, long: f32, thick: f32) {
    while m.parts.len() < n { let (x, y, z, tone) = (g.any(), g.any(), 0.03 + g.rnd(), g.rnd()); m.parts.push(Part { x, y, z, tone, ..Default::default() }); }
    m.parts.truncate(n);
    let (sx, sy) = (g.fw * 0.62, g.fh * 0.62);
    let mut parts = std::mem::take(&mut m.parts);
    for p in &mut parts {
        p.z -= speed * g.dt;
        if p.z < 0.035 { (p.x, p.y, p.z) = (g.any(), g.any(), 1.0 + g.rnd() * 0.05); }
        let (x, y) = (g.cx + p.x * sx * 0.25 / p.z, g.cy + p.y * sy * 0.25 / p.z);
        if x < -40.0 || y < -40.0 || x > g.fw + 40.0 || y > g.fh + 40.0 { continue; }
        let zb = p.z + long;
        let (ox, oy) = (g.cx + p.x * sx * 0.25 / zb, g.cy + p.y * sy * 0.25 / zb);
        let near = (1.0 - p.z).clamp(0.0, 1.0);
        let v = g.band(p.tone * 0.85);
        let c = mix(g.pal(0.15 + p.tone * 0.8), WHITE, 0.30 + near * 0.2);
        let r = (0.35 + near * near * 1.15 + v * 0.5) * thick * g.u;
        let a = near.powf(1.3) * (0.35 + v * 1.1);
        if (x - ox).hypot(y - oy) > 1.4 { g.line2(x, y, ox, oy, r * 0.75, c, dim(c, 0.05), a); }
        if near > 0.6 { g.star(x, y, r * 0.9, c, a * 0.8); } else { g.disc(x, y, r, c, a); }
    }
    m.parts = parts;
}

fn dust(g: &mut G, tone: f32, a: f32) {
    // туманность за звёздами: мягкие пятна медленно меняются
    for k in 0..5 {
        let f = k as f32;
        let c = g.pal((tone + f * 0.13).fract());
        let (x, y) = (g.fw * (0.5 + 0.42 * sin(f * 2.4 + g.t * 0.03)), g.fh * (0.5 + 0.36 * cos(f * 1.7 + g.t * 0.025)));
        g.glow(x, y, g.m * (0.42 + 0.12 * sin(f + g.t * 0.05)), c, a);
    }
}

pub fn stars(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let a = 0.05 + g.bass * 0.11;
    dust(g, 0.15, a);
    let n = g.many(460.0, 150, 1300);
    let speed = 0.05 + g.level * 0.34 + g.kick * 0.20;
    flight(g, m, n, speed, 0.012 + speed * 0.055, 1.0);
}

pub fn warp(g: &mut G, m: &mut Mem) {
    g.fade(0.30);
    // прыжок: скорость взлетает на ударе и медленно спадает
    m.turn = (m.turn * (-g.dt * 1.5).exp()).max(g.kick);
    let speed = 0.10 + g.level * 0.75 + m.turn * 1.35;
    let n = g.many(420.0, 150, 1100);
    flight(g, m, n, speed, 0.03 + speed * 0.12, 0.85);
    let c = g.pal(0.6);
    g.glow(g.cx, g.cy, g.m * (0.10 + m.turn * 0.22), c, 0.05 + m.turn * 0.28);
    g.glow(g.cx, g.cy, g.m * 0.04, WHITE, 0.10 + m.turn * 0.35);
    if g.beat { m.more.push(Part { life: 1.0, ..Default::default() }); }
    for p in &mut m.more { p.life -= g.dt * 1.5; p.x += g.dt * (0.4 + p.x * 3.0); }
    m.more.retain(|p| p.life > 0.0);
    for p in m.more.clone() { g.ring(g.cx, g.cy, p.x * g.m, (0.6 + p.x * 3.0) * g.u, c, p.life * p.life * 0.30); }
}

/// Дальние звёзды для чёрной дыры: у центра свет огибает тень.
pub fn far_stars(g: &mut G, _: &mut Mem) {
    for i in 0..170 {
        let (x, y) = ((hash(i, 31) - 0.5) * g.fw, (hash(i, 32) - 0.5) * g.fh);
        let r = x.hypot(y);
        let hole = g.m * 0.15;
        if r < hole * 1.5 { continue; }
        let k = 1.0 + (hole / r).powi(2) * 1.6;
        let c = mix(g.pal(0.6 + hash(i, 33) * 0.4), WHITE, 0.5);
        let blink = 0.55 + 0.45 * sin(g.t * (1.0 + hash(i, 34) * 3.0) + i as f32);
        g.disc(g.cx + x * k, g.cy + y * k, (0.35 + hash(i, 35).powi(4) * 0.9) * g.u, c, (0.20 + g.high * 0.9) * blink);
    }
}

pub fn dot_plane(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let rows = 34;
    remember(g, m, 22.0, rows + 1);
    m.turn += g.dt * 0.12;
    let n = g.many(46.0, 26, 78);
    let e = g.eye_at(sin(m.turn) * 0.55, 0.62, 2.7, 0.60, 0.56);
    let l = inks(g, 0.05, 1.0);
    let hist = std::mem::take(&mut m.hist);
    for (k, row) in hist.iter().enumerate().rev() {
        let z = -1.0 + 2.0 * (k as f32 + m.clock) / rows as f32;
        let near = 1.0 - k as f32 / rows as f32;
        for i in 0..n {
            let f = i as f32 / (n - 1) as f32;
            let v = G::was(row, (f * 2.0 - 1.0).abs() * 0.85) * (0.45 + near * 0.55);
            let (x, y, s) = e.see([f * 2.6 - 1.3, 0.16 - v * 0.72, z]);
            let c = ink(&l, 0.12 + v * 0.95);
            g.disc(x, y, (0.55 + near * 0.55 + v * 1.7) * g.u * s, c, 0.16 + near * 0.22 + v * 0.95);
            // отражение под плоскостью
            if v > 0.12 { let q = e.see([f * 2.6 - 1.3, 0.16 + v * 0.30, z]); g.disc(q.0, q.1, 0.6 * g.u * s, c, v * 0.16); }
        }
    }
    m.hist = hist;
}

/// Рельеф закрытыми гранями: дальние ряды рисуются первыми, ближние их закрывают.
pub fn wire(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let rows = 26;
    remember(g, m, 13.0, rows + 2);
    let n = 34;
    let e = g.eye_at(0.0, 0.34, 1.9, 0.78, 0.50);
    let l = inks(g, 0.05, 1.0);
    let c = ink(&l, 0.7);
    g.glow(g.cx, g.fh * 0.36, g.m * 0.55, c, 0.05 + g.bass * 0.20);
    let hist = std::mem::take(&mut m.hist);
    let at = |k: usize, i: usize| -> (f32, f32, f32) {
        let f = i as f32 / (n - 1) as f32;
        let u = (f * 2.0 - 1.0).abs();
        let q = k as f32 + m.clock;
        let v = hist.get(k).map_or(0.0, |r| G::was(r, u * 0.85)) * (1.0 - q / rows as f32 * 0.35);
        let hill = noise(i as f32 * 0.55, (k as f32 - m.n as f32) * 0.4) * 0.05 * u;
        let p = e.see([(f - 0.5) * 3.4, 0.42 - v * 0.62 - hill, -0.85 + q * 0.125]);
        (p.0, p.1, v)
    };
    for k in (0..rows.min(hist.len().saturating_sub(1))).rev() {
        let near = 1.0 - k as f32 / rows as f32;
        let a: Vec<_> = (0..n).map(|i| at(k, i)).collect();
        let b: Vec<_> = (0..n).map(|i| at(k + 1, i)).collect();
        for i in 0..n - 1 {
            let v = (a[i].2 + a[i + 1].2 + b[i].2 + b[i + 1].2) * 0.25;
            let slope = (a[i].2 - a[i + 1].2) * 2.2 + 0.25;
            let c = dim(ink(&l, 0.10 + v * 0.8), (0.05 + v * 0.30 + slope.max(0.0) * 0.10) * (0.35 + near * 0.65));
            g.poly(&[(a[i].0, a[i].1), (a[i + 1].0, a[i + 1].1), (b[i + 1].0, b[i + 1].1), (b[i].0, b[i].1)], 1.0, true, |_, _| c);
        }
        let pts: Vec<(f32, f32)> = a.iter().map(|p| (p.0, p.1)).collect();
        let hs: Vec<f32> = a.iter().map(|p| p.2).collect();
        g.trace(&pts, false, (0.35 + near * 0.45) * g.u, |t| { let v = hs[(t * (n - 1) as f32) as usize]; dim(ink(&l, 0.25 + v * 0.9), (0.15 + near * 0.45) * (0.55 + v * 1.3)) });
        for i in (0..n).step_by(1) { let v = a[i].2; g.line(a[i].0, a[i].1, b[i].0, b[i].1, 0.35 * g.u, ink(&l, 0.25 + v * 0.8), (0.06 + near * 0.22) * (0.5 + v * 1.6)); }
    }
    m.hist = hist;
}

pub fn galaxy(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.10 + g.bass * 0.34);
    let n = g.many(2100.0, 700, 5200);
    let e = g.eye(0.25 * sin(g.t * 0.07), 1.02 + 0.10 * sin(g.t * 0.09), 3.0, 0.62);
    let l = inks(g, 0.10, 1.0);
    let loud: Vec<f32> = (0..=32).map(|i| g.band(i as f32 / 32.0 * 0.85)).collect();
    for i in 0..n as i32 {
        let (h, k, q) = (hash(i, 1), hash(i, 2), hash(i, 3));
        let r = h.powf(0.62) * 1.02 + 0.03;
        let v = loud[(r.min(1.0) * 32.0) as usize];
        let arm = (i % 4) as f32 * PI * 0.5;
        let spread = (k - 0.5) * (q - 0.5) * 2.6 * (0.45 + r * 0.4);
        let a = arm + r * 3.9 + spread - m.turn * (1.35 - r * 0.6);
        let thick = (hash(i, 4) - 0.5) * 0.20 * (1.0 - r).max(0.08) + (hash(i, 5) - 0.5) * v * 0.16;
        let (x, y, s) = e.see([cos(a) * r, thick, sin(a) * r]);
        let big = hash(i, 6).powi(9);
        let c = mix(ink(&l, (1.0 - r) * 0.75 + q * 0.25), WHITE, (0.55 - r).max(0.0) + big * 0.5);
        g.disc(x, y, (0.42 + big * 1.4 + v * 0.35) * g.u * s, c, (0.12 + v * 0.62 + big * 0.5) * s);
    }
    // пылевые рукава и ядро
    for i in 0..40 {
        let f = i as f32 / 40.0;
        let (arm, r) = ((i % 4) as f32 * PI * 0.5, 0.12 + f * 0.85);
        let a = arm + r * 3.9 - m.turn * (1.35 - r * 0.6);
        let (x, y, _) = e.see([cos(a) * r, 0.0, sin(a) * r]);
        let c = ink(&l, 0.15 + (1.0 - f) * 0.5);
        g.glow(x, y, g.m * (0.10 + f * 0.05), c, 0.05 + loud[(r.min(1.0) * 32.0) as usize] * 0.13);
    }
    let c = ink(&l, 0.9);
    g.glow(g.cx, g.cy, g.m * (0.16 + g.bass * 0.07), c, 0.35 + g.bass * 0.6);
    g.glow(g.cx, g.cy, g.m * 0.05, WHITE, 0.7 + g.kick * 0.5);
    if g.beat { let (own, size) = (g.rnd() * TAU, 0.25 + g.rnd() * 0.65); m.parts.push(Part { own, size, life: 0.9, full: 0.9, ..Default::default() }); }
    for p in &mut m.parts { p.life -= g.dt; }
    m.parts.retain(|p| p.life > 0.0);
    for p in m.parts.clone() {
        let k = p.life / p.full;
        let (x, y, _) = e.see([cos(p.own - m.turn) * p.size, 0.0, sin(p.own - m.turn) * p.size]);
        g.star(x, y, (1.0 + k * 1.8) * g.u, WHITE, k * k * 1.2);
        for d in [0.0f32, PI * 0.5, PI, PI * 1.5] { g.tail(x, y, x + d.cos() * 16.0 * k * g.u, y + d.sin() * 16.0 * k * g.u, 0.4 * g.u, WHITE, k); }
    }
}

pub fn dna(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.55 + g.level * 1.5);
    let n = g.many(38.0, 22, 64);
    let far = g.m * 0.27;
    let pal = [g.pal(0.25), g.pal(0.85)];
    let mut parts: Vec<(f32, usize, usize)> = Vec::new(); // глубина, пара, нить (2 — перемычка)
    let at = |g: &G, i: usize, s: usize| {
        let f = i as f32 / (n - 1) as f32;
        let v = g.band((f * 2.0 - 1.0).abs() * 0.85);
        let a = f * 13.0 + m.turn + s as f32 * PI * 0.86;
        let r = far * (0.62 + v * 0.62);
        let y = g.cy + (f - 0.5) * g.fh * 0.10 + sin(a) * r;
        ((f * 1.12 - 0.06) * g.fw, y, cos(a), v)
    };
    for i in 0..n { for s in 0..2 { parts.push((at(g, i, s).2, i, s)); } parts.push(((at(g, i, 0).2 + at(g, i, 1).2) * 0.5, i, 2)); }
    parts.sort_by(|a, b| a.0.total_cmp(&b.0));
    for (z, i, s) in parts {
        let near = 0.5 + 0.5 * z;
        if s == 2 {
            let (p, q) = (at(g, i, 0), at(g, i, 1));
            let kinds = [g.pal(0.10), g.pal(0.95), g.pal(0.55), g.pal(0.38)];
            let (a, b) = (kinds[(hash(i as i32, 8) * 3.99) as usize], kinds[(hash(i as i32, 9) * 3.99) as usize]);
            let (mx, my) = ((p.0 + q.0) * 0.5, (p.1 + q.1) * 0.5);
            let k = 0.20 + near * 0.45 + p.3 * 0.6;
            g.stick(p.0, p.1, mx, my, 0.9 * g.u, dim(a, k), 0.9);
            g.stick(mx, my, q.0, q.1, 0.9 * g.u, dim(b, k), 0.9);
            g.disc(mx, my, 0.7 * g.u, WHITE, k * 0.5);
            continue;
        }
        let p = at(g, i, s);
        let c = pal[s];
        if i + 1 < n { let q = at(g, i + 1, s); g.stick(p.0, p.1, q.0, q.1, (0.7 + near * 0.9) * g.u, dim(c, 0.25 + near * 0.60), 1.0); }
        let r = (1.9 + near * 1.7 + p.3 * 4.2) * g.u;
        g.round(p.0, p.1, r, 1.0, |d| dim(mix(c, WHITE, (1.0 - d) * 0.35), (0.30 + near * 0.75) * (1.0 - d * d * 0.55)), true);
        g.glow(p.0 - r * 0.3, p.1 - r * 0.35, r * 0.55, WHITE, 0.55 * near);
        if p.3 > 0.25 { g.glow(p.0, p.1, r * 3.0, c, p.3 * 0.35 * near); }
    }
}

pub fn sphere(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.22 + g.mid * 0.6);
    let n = g.many(1000.0, 400, 2400);
    let e = g.eye(m.turn, 0.35 + 0.18 * sin(g.t * 0.2), 3.0, 0.30 * (1.0 + g.bass * 0.10 + g.kick * 0.03));
    let l = inks(g, 0.05, 1.0);
    let loud: Vec<f32> = (0..=48).map(|i| g.band(i as f32 / 48.0 * 0.9)).collect();
    let core = ink(&l, 0.3);
    g.glow(g.cx, g.cy, g.m * 0.34, core, 0.16 + g.bass * 0.55);
    for i in 0..n {
        let p = ball(i, n);
        // пятна громкости гуляют по поверхности
        let zone = noise(p[0] * 1.6 + g.t * 0.25 + 9.0, p[1] * 1.6 + p[2] * 1.3 + 9.0);
        let v = loud[(((p[1].abs() * 0.55 + zone * 0.45) * 48.0) as usize).min(48)];
        let r = 1.0 + v * v * 0.62 * (0.4 + zone);
        let (x, y, s) = e.see([p[0] * r, p[1] * r, p[2] * r]);
        let near = ((s - 0.74) * 1.7).clamp(0.03, 1.0);
        let c = ink(&l, 0.15 + v * 0.55 + near * 0.25);
        if v > 0.28 { let q = e.see(p); g.line2(q.0, q.1, x, y, 0.3 * g.u, BLACK, c, near * v * 0.9); }
        g.disc(x, y, (0.38 + near * 0.55 + v * 0.8) * g.u, c, near * near * (0.38 + v * 1.2));
    }
    // орбиты вокруг
    for k in 0..2 {
        let f = k as f32;
        let pts: Vec<(f32, f32)> = (0..80).map(|i| { let a = i as f32 / 80.0 * TAU; let r = 1.38 + f * 0.16; let p = e.see([cos(a) * r, sin(a) * r * (0.35 - f * 0.7), sin(a) * r]); (p.0, p.1) }).collect();
        let head = (g.t * (0.10 + f * 0.06)).fract();
        g.trace(&pts, true, 0.4 * g.u, |t| dim(ink(&l, 0.8), 0.10 + 0.8 * (1.0 - (head - t).rem_euclid(1.0)).powi(9)));
    }
}

const CUBE: [V; 8] = [[-1.0, -1.0, -1.0], [1.0, -1.0, -1.0], [1.0, 1.0, -1.0], [-1.0, 1.0, -1.0], [-1.0, -1.0, 1.0], [1.0, -1.0, 1.0], [1.0, 1.0, 1.0], [-1.0, 1.0, 1.0]];
const FACES: [[usize; 4]; 6] = [[0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [4, 5, 1, 0], [3, 2, 6, 7]];
const EDGES: [(usize, usize); 12] = [(0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7), (7, 4), (0, 4), (1, 5), (2, 6), (3, 7)];

pub fn cube(g: &mut G, m: &mut Mem) {
    g.fade(0.25);
    m.turn += g.dt * (0.35 + g.mid * 1.1);
    let mut shells: Vec<Vec<(f32, f32)>> = Vec::new();
    for k in 0..3 {
        let f = k as f32 / 2.0;
        let v = g.group(f * 0.55, f * 0.55 + 0.22);
        let e = g.eye(m.turn * [1.0, -0.8, 0.6][k], 0.45 + 0.35 * sin(m.turn * 0.5 + f), 4.2, 0.095 + f * 0.115 + v * 0.055 + g.kick * 0.008);
        let c = g.pal(0.95 - f * 0.65);
        let pts: Vec<(f32, f32, f32)> = CUBE.iter().enumerate().map(|(i, p)| { let q = 1.0 + g.band(i as f32 / 8.0 * 0.85) * 0.32; e.see(p.map(|v| v * q)) }).collect();
        for q in FACES {
            let s: Vec<(f32, f32)> = q.iter().map(|&i| (pts[i].0, pts[i].1)).collect();
            g.poly(&s, 0.025 + v * 0.06, false, |_, _| c);
        }
        for (a, b) in EDGES {
            let near = ((pts[a].2 + pts[b].2) * 0.5 - 0.6).clamp(0.15, 1.0);
            g.line(pts[a].0, pts[a].1, pts[b].0, pts[b].1, 2.6 * g.u, c, 0.06 + v * 0.10);
            g.line(pts[a].0, pts[a].1, pts[b].0, pts[b].1, (0.45 + near * 0.6 + v * 0.5) * g.u, mix(c, WHITE, 0.25), near * (0.45 + v * 0.8));
        }
        for p in &pts { g.star(p.0, p.1, (1.0 + v * 1.8) * p.2 * g.u, c, 0.55 + v * 0.6); }
        shells.push(pts.iter().map(|p| (p.0, p.1)).collect());
    }
    // нити между одинаковыми вершинами: видно четвёртое измерение
    let c = g.pal(0.5);
    for w in 0..2 { for i in 0..8 { let (a, b) = (shells[w][i], shells[w + 1][i]); g.line(a.0, a.1, b.0, b.1, 0.35 * g.u, c, 0.16 + g.level * 0.35); } }
    g.glow(g.cx, g.cy, g.m * 0.12, c, g.bass * 0.55);
}

pub fn torus(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.25 + g.mid * 0.7);
    let (nu, nv) = (g.many(110.0, 60, 190), 24);
    let e = g.eye(m.turn * 0.45, 0.95 + 0.30 * sin(g.t * 0.23), 3.2, 0.36);
    let l = inks(g, 0.05, 1.0);
    for i in 0..nu {
        let f = i as f32 / nu as f32;
        let v = g.band((f * 2.0 - 1.0).abs() * 0.9);
        let (a, tube) = (f * TAU, 0.27 + v * 0.26 + g.kick * 0.012);
        let (ca, sa) = (cos(a), sin(a));
        for j in 0..nv {
            // точки навиты спиралью
            let b = (j as f32 + f * 3.0) / nv as f32 * TAU + m.turn * 1.6;
            let (cb, sb) = (cos(b), sin(b));
            let r = 0.86 + tube * cb;
            let n = [ca * cb, sb, sa * cb];
            let (x, y, s) = e.see([ca * r, sb * tube, sa * r]);
            let near = ((s - 0.70) * 1.5).clamp(0.0, 1.0);
            let day = (-dot(n, LIGHT)).max(0.0);
            let front = e.face(n).max(0.0);
            let c = ink(&l, 0.10 + f * 0.45 + v * 0.35 + day * 0.15);
            let rim = (1.0 - front).powi(3) * 0.35;
            g.disc(x, y, (0.42 + near * 0.75 + v * 0.55) * g.u, c, (0.05 + front * 0.30 + day * 0.28 + rim) * (0.45 + near * 0.55) * (0.6 + v * 1.7));
        }
    }
    let c = ink(&l, 0.55);
    g.glow(g.cx, g.cy, g.m * 0.20, c, g.bass * 0.38);
}

pub fn gyro(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = 5;
    if m.a.len() != n { m.a = vec![0.0; n]; }
    m.turn += g.dt * 0.22;
    let l = inks(g, 0.08, 1.0);
    for k in 0..n {
        let f = k as f32 / (n - 1) as f32;
        let v = g.group(f * 0.8, f * 0.8 + 0.16);
        m.a[k] += g.dt * (0.35 + v * 3.4) * if k & 1 == 0 { 1.0 } else { -1.0 };
        let r = 0.36 + f * 0.62;
        let (tx, ty) = (m.turn * (1.0 - f * 0.4) + f * 1.5, m.a[k] * 0.45 + f * 2.2);
        let e = g.eye(ty, tx, 3.4, 0.43);
        let c = ink(&l, 0.10 + f * 0.8);
        // обод — лента с шириной: две кромки, перемычки и светлая середина
        let at = |a: f32, w: f32| e.see([cos(a) * r, w, sin(a) * r]);
        let steps = 72;
        let wide = 0.030 + v * 0.035;
        for i in 0..steps {
            let (a, b) = (i as f32 / steps as f32 * TAU, (i + 1) as f32 / steps as f32 * TAU);
            let (p, q, s, t) = (at(a, -wide), at(b, -wide), at(b, wide), at(a, wide));
            let near = ((p.2 - 0.72) * 1.7).clamp(0.05, 1.0);
            let shine = sin(a * 2.0 + m.a[k]).max(0.0).powi(6);
            g.poly(&[(p.0, p.1), (q.0, q.1), (s.0, s.1), (t.0, t.1)], near * (0.16 + v * 0.40), false, |_, _| mix(c, WHITE, shine * 0.6));
            g.line(p.0, p.1, q.0, q.1, 0.4 * g.u, c, near * (0.35 + v * 0.8));
            g.line(t.0, t.1, s.0, s.1, 0.4 * g.u, c, near * (0.35 + v * 0.8));
            if i % 6 == 0 { g.line(p.0, p.1, t.0, t.1, 0.35 * g.u, c, near * 0.5); }
        }
        let p = at(m.a[k] * 1.7, 0.0);
        g.star(p.0, p.1, (1.8 + v * 2.6) * p.2 * g.u, c, 0.8 + v * 0.6);
    }
    let c = ink(&l, 0.9);
    g.glow(g.cx, g.cy, g.m * (0.13 + g.bass * 0.10), c, 0.22 + g.bass * 0.7);
    g.round(g.cx, g.cy, g.m * (0.030 + g.bass * 0.028), 1.0, |d| mix([1.2; 3], c, d), false);
}

pub fn tube(g: &mut G, m: &mut Mem) {
    g.fade(0.35);
    m.turn += g.dt * (0.30 + g.mid * 1.5);
    m.clock = (m.clock + g.dt * (0.9 + g.level * 4.2 + g.kick * 2.2)).rem_euclid(1000.0);
    let (rings, per) = (46, g.many(30.0, 16, 54));
    let l = inks(g, 0.02, 1.0);
    for k in (0..rings).rev() {
        let q = k as f32 + 1.0 - m.clock.fract();
        let id = k as i32 + m.clock as i32;
        let z = 0.10 + q * 0.105;
        let near = (1.0 - q / rings as f32).clamp(0.0, 1.0);
        let v = g.band((k as f32 / rings as f32 * 0.9).min(0.9));
        let (bx, by) = (sin(q * 0.11 + g.t * 0.35) * 0.55 * z * z * 0.22, cos(q * 0.09 + g.t * 0.28) * 0.42 * z * z * 0.22);
        let r = (0.40 - v * 0.12) / z * 0.34;
        for i in 0..per {
            let f = i as f32 / per as f32;
            let a = f * TAU + id as f32 * 0.085 + m.turn * (0.5 + q * 0.02);
            let (x, y) = (g.cx + (cos(a) * r + bx / z) * g.m, g.cy + (sin(a) * r + by / z) * g.m);
            if x < -20.0 || y < -20.0 || x > g.fw + 20.0 || y > g.fh + 20.0 { continue; }
            // светящиеся полосы бегут по стенкам
            let lane = sin(f * TAU * 3.0 + id as f32 * 0.22).max(0.0).powi(3);
            let c = ink(&l, (f * 2.0 - 1.0).abs() * 0.5 + near * 0.35 + v * 0.2);
            let size = (0.30 + near.powi(3) * 2.0 + v * 0.5) * g.u;
            let k = near.powf(1.3) * (0.16 + lane * 0.55 + v * 0.75);
            if near > 0.72 { g.line2(x, y, g.cx + (x - g.cx) * 0.93, g.cy + (y - g.cy) * 0.93, size * 0.7, c, BLACK, k); }
            g.disc(x, y, size, c, k);
        }
    }
    let c = ink(&l, 0.9);
    g.glow(g.cx, g.cy, g.m * (0.07 + g.bass * 0.10), c, 0.12 + g.bass * 0.35);
}

pub fn bars3d(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let (nx, nz) = (g.many(15.0, 9, 22), 9usize);
    remember(g, m, 9.0, nz);
    m.turn += g.dt * 0.10;
    let turn = 0.62 * sin(m.turn);
    let e = g.eye_at(turn, 0.56, 3.3, 0.56, 0.60);
    let l = inks(g, 0.05, 1.0);
    // пол с сеткой
    for i in 0..=nx { let x = (i as f32 / nx as f32 * 2.0 - 1.0) * 1.35; let (a, b) = (e.see([x, 0.3, -0.85]), e.see([x, 0.3, 0.85])); g.line(a.0, a.1, b.0, b.1, 0.3 * g.u, l[20], 0.10); }
    for i in 0..=nz { let z = (i as f32 / nz as f32 * 2.0 - 1.0) * 0.85; let (a, b) = (e.see([-1.35, 0.3, z]), e.see([1.35, 0.3, z])); g.line(a.0, a.1, b.0, b.1, 0.3 * g.u, l[20], 0.10); }
    let mut list: Vec<(f32, usize, usize)> = (0..nz).flat_map(|z| (0..nx).map(move |x| (x, z))).map(|(x, z)| {
        let p = [(x as f32 + 0.5) / nx as f32 * 2.7 - 1.35, 0.0, (z as f32 + 0.5) / nz as f32 * 1.7 - 0.85];
        (e.see(p).2, x, z)
    }).collect();
    list.sort_by(|a, b| a.0.total_cmp(&b.0));
    let hist = std::mem::take(&mut m.hist);
    for (_, x, z) in list {
        let u = (x as f32 + 0.5) / nx as f32;
        let v = if z == 0 { g.band(u * 0.92) } else { hist.get(z).map_or(0.0, |r| G::was(r, u * 0.92)) * (1.0 - z as f32 / nz as f32 * 0.35) };
        let (cx, cz) = (u * 2.7 - 1.35, (z as f32 + 0.5) / nz as f32 * 1.7 - 0.85);
        let (hw, hd, top) = (1.35 / nx as f32 * 0.74, 0.85 / nz as f32 * 0.74, 0.3 - 0.02 - v * 0.95);
        let q: Vec<V> = CUBE.iter().map(|p| [cx + p[0] * hw, if p[1] < 0.0 { top } else { 0.3 }, cz + p[2] * hd]).collect();
        let c = ink(&l, 0.10 + u * 0.30 + v * 0.60);
        let s: Vec<(f32, f32, f32)> = q.iter().map(|p| e.see(*p)).collect();
        for (k, face) in FACES.iter().enumerate() {
            if k == 5 { continue; }
            let n = [[0.0, 0.0, -1.0], [0.0, 0.0, 1.0], [-1.0, 0.0, 0.0], [1.0, 0.0, 0.0], [0.0, -1.0, 0.0], [0.0, 1.0, 0.0]][k];
            let pts: Vec<(f32, f32)> = face.iter().map(|&i| (s[i].0, s[i].1)).collect();
            // грань видна, если обходится по часовой стрелке
            let area = (0..4).map(|i| pts[i].0 * pts[(i + 1) % 4].1 - pts[(i + 1) % 4].0 * pts[i].1).sum::<f32>();
            if area <= 0.0 { continue; }
            let day = 0.14 + 0.50 * (-dot(n, LIGHT)).max(0.0) + if k == 4 { 0.30 + v * 0.55 } else { 0.0 };
            let (y0, y1) = (s[face[0]].1.min(s[face[2]].1), s[face[0]].1.max(s[face[2]].1));
            g.poly(&pts, 1.0, true, |_, y| dim(c, day * if k == 4 { 1.0 } else { 0.45 + 0.75 * (1.0 - (y - y0) / (y1 - y0).max(1.0)) }));
            if k == 4 { g.trace(&pts, true, 0.4 * g.u, |_| dim(mix(c, WHITE, 0.4), 0.25 + v * 0.8)); }
        }
    }
    m.hist = hist;
}

pub fn icosa(g: &mut G, m: &mut Mem) {
    g.fade(0.22);
    m.turn += g.dt * (0.28 + g.mid * 0.9);
    let e = g.eye(m.turn, 0.45 + 0.5 * sin(m.turn * 0.37), 3.4, 0.27 * (1.0 + g.bass * 0.18 + g.kick * 0.05));
    let p = 1.618_034f32;
    let raw: Vec<V> = [[0.0, 1.0, p], [0.0, 1.0, -p], [0.0, -1.0, p], [0.0, -1.0, -p], [1.0, p, 0.0], [1.0, -p, 0.0], [-1.0, p, 0.0], [-1.0, -p, 0.0], [p, 0.0, 1.0], [p, 0.0, -1.0], [-p, 0.0, 1.0], [-p, 0.0, -1.0]].into_iter().map(norm).collect();
    let far = |a: V, b: V| ((a[0] - b[0]).powi(2) + (a[1] - b[1]).powi(2) + (a[2] - b[2]).powi(2)).sqrt();
    let v: Vec<f32> = (0..12).map(|i| g.band(i as f32 / 12.0 * 0.9)).collect();
    let pts: Vec<V> = raw.iter().zip(&v).map(|(q, k)| q.map(|c| c * (1.0 + k * 0.30))).collect();
    let s: Vec<(f32, f32, f32)> = pts.iter().map(|q| e.see(*q)).collect();
    let mut faces: Vec<(f32, [usize; 3])> = Vec::new();
    for a in 0..12 { for b in a + 1..12 { for c in b + 1..12 {
        if far(raw[a], raw[b]) < 1.1 && far(raw[b], raw[c]) < 1.1 && far(raw[a], raw[c]) < 1.1 { faces.push((s[a].2 + s[b].2 + s[c].2, [a, b, c])); }
    } } }
    faces.sort_by(|a, b| a.0.total_cmp(&b.0));
    let l = inks(g, 0.05, 1.0);
    let c = ink(&l, 0.6);
    g.glow(g.cx, g.cy, g.m * 0.24, c, 0.20 + g.bass * 0.7);
    for (z, f) in faces {
        let n = norm(std::array::from_fn(|i| pts[f[0]][i] + pts[f[1]][i] + pts[f[2]][i]));
        let (front, loud) = (e.face(n), (v[f[0]] + v[f[1]] + v[f[2]]) / 3.0);
        let day = (-dot(n, LIGHT)).max(0.0);
        let c = ink(&l, 0.12 + loud * 0.6 + day * 0.28);
        let tri: Vec<(f32, f32)> = f.iter().map(|&i| (s[i].0, s[i].1)).collect();
        // гранёное стекло: задние грани просвечивают сквозь передние
        if front > 0.0 {
            let glint = front.powi(18) * 0.55;
            g.poly(&tri, 0.34, true, |_, _| dim(c, 0.10 + day * 0.35));
            g.poly(&tri, 0.10 + day * 0.32 + loud * 0.35 + glint, false, |_, _| mix(c, WHITE, glint));
        } else { g.poly(&tri, 0.06 + loud * 0.10, false, |_, _| c); }
        let k = if front > 0.0 { 0.55 } else { 0.16 } + loud * 0.5;
        g.trace(&tri, true, (0.35 + (z / 3.0 - 0.75).max(0.0)) * g.u, |_| dim(mix(c, WHITE, 0.35), k));
    }
    for i in 0..12 {
        let q = e.see(raw[i].map(|c| c * (1.18 + v[i] * 1.15)));
        let c = ink(&l, 0.45 + v[i] * 0.5);
        g.line2(s[i].0, s[i].1, q.0, q.1, (0.6 + v[i] * 0.7) * g.u, mix(c, WHITE, 0.3), dim(c, 0.05), 0.25 + v[i]);
        g.star(s[i].0, s[i].1, (0.9 + v[i] * 1.6) * s[i].2 * g.u, c, 0.5 + v[i] * 0.7);
    }
}

pub fn waves3d(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    if g.beat { let (x, y) = (g.any() * 0.6, g.any() * 0.6); m.parts.push(Part { x, y, life: 2.2, full: 2.2, size: (0.5 + g.bass) * g.punch.min(1.3), ..Default::default() }); }
    for p in &mut m.parts { p.life -= g.dt; }
    m.parts.retain(|p| p.life > 0.0);
    if m.parts.len() > 8 { m.parts.remove(0); }
    m.turn += g.dt * 0.10;
    let e = g.eye_at(m.turn.sin() * 0.7, 0.66, 2.9, 0.60, 0.53);
    let n = 50;
    let loud: Vec<f32> = (0..=40).map(|i| g.band(i as f32 / 40.0 * 0.88)).collect();
    let height = |x: f32, z: f32| {
        let r = (x * x + z * z).sqrt();
        let v = loud[((r / 1.6).min(1.0) * 40.0) as usize];
        let mut h = v * 0.24 * (0.6 + 0.4 * sin(r * 12.0 - g.t * 4.0)) + 0.02 * sin(x * 4.0 + g.t) * sin(z * 3.0 - g.t * 0.8);
        for p in &m.parts {
            let (d, age) = (((x - p.x).powi(2) + (z - p.y).powi(2)).sqrt(), p.full - p.life);
            let q = d - age * 1.05;
            if q.abs() < 0.30 { h += cos(q * 21.0) * (1.0 - q.abs() / 0.30) * p.size * 0.13 * (p.life / p.full); }
        }
        h
    };
    let grid: Vec<V> = (0..=n).flat_map(|j| (0..=n).map(move |i| (i, j))).map(|(i, j)| { let (x, z) = (i as f32 / n as f32 * 2.7 - 1.35, j as f32 / n as f32 * 2.7 - 1.35); [x, 0.12 - height(x, z), z] }).collect();
    let s: Vec<(f32, f32, f32)> = grid.iter().map(|p| e.see(*p)).collect();
    let l = inks(g, 0.03, 1.0);
    let mut cells: Vec<(f32, usize)> = (0..n).flat_map(|j| (0..n).map(move |i| j * (n + 1) + i)).map(|q| (s[q].2, q)).collect();
    cells.sort_by(|a, b| a.0.total_cmp(&b.0));
    let half = norm([-0.35, -0.75, 0.60]);
    for (z, q) in cells {
        let (a, b, d) = (grid[q], grid[q + 1], grid[q + n + 1]);
        let mut nn = cross(a, d, b);
        if nn[1] > 0.0 { nn = nn.map(|v| -v); }
        let (high, shine) = ((0.12 - a[1]) * 2.6, dot(nn, half).max(0.0).powi(18));
        let slope = (nn[0] * -0.5 + nn[2] * 0.5 + 0.5).clamp(0.0, 1.0);
        let c = ink(&l, 0.10 + high * 0.75 + slope * 0.18);
        let k = (0.16 + high.max(0.0) * 0.85 + slope * 0.26) * ((z - 0.55) * 1.7).clamp(0.2, 1.1);
        let col = [c[0] * k + shine * 0.28, c[1] * k + shine * 0.28, c[2] * k + shine * 0.28];
        let pts = [(s[q].0, s[q].1), (s[q + 1].0, s[q + 1].1), (s[q + n + 2].0, s[q + n + 2].1), (s[q + n + 1].0, s[q + n + 1].1)];
        let (mx, my) = ((pts[0].0 + pts[2].0) * 0.5, (pts[0].1 + pts[2].1) * 0.5);
        g.poly(&pts.map(|p| (mx + (p.0 - mx) * 1.10, my + (p.1 - my) * 1.10)), 1.0, true, |_, _| col);
    }
    for j in (0..=n).step_by(4) {
        let p: Vec<(f32, f32)> = (0..=n).map(|i| { let q = s[j * (n + 1) + i]; (q.0, q.1) }).collect();
        let k = 0.10 + g.level * 0.22;
        g.trace(&p, false, 0.35 * g.u, |t| dim(ink(&l, 0.45 + t * 0.4), k));
    }
}

/// Перекрученные ленты с двумя сторонами разного цвета.
pub fn ribbons(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.35 + g.level * 0.9);
    let e = g.eye(sin(m.turn * 0.20) * 0.4, 0.15, 3.0, 0.60);
    let l = inks(g, 0.02, 1.0);
    let steps = 260;
    let wide = (g.fw / g.fh).clamp(1.0, 2.3);
    let mut quads: Vec<(f32, [(f32, f32); 4], C)> = Vec::new();
    for k in 0..5 {
        let f = k as f32;
        let v = g.group(f * 0.17, f * 0.17 + 0.15);
        let at = |t: f32| -> (V, V) {
            let q = t * 5.2 + m.turn + f * 1.26;
            let c = [(t * 2.0 - 1.0) * 1.15 * wide, sin(q) * (0.20 + v * 0.42) + sin(q * 0.43 + f) * 0.18, cos(q * 0.9 + f) * 0.42];
            let a = t * 8.5 + m.turn * 1.4 + f * 2.0;
            let w = (0.050 + v * 0.13) * sin(t * PI).max(0.0).powf(0.4);
            (c, [0.0, cos(a) * w, sin(a) * w])
        };
        for i in 0..steps {
            let (t0, t1) = (i as f32 / steps as f32, (i as f32 + 1.9) / steps as f32);
            let ((c0, w0), (c1, w1)) = (at(t0), at(t1.min(1.0)));
            let q: [V; 4] = [std::array::from_fn(|n| c0[n] - w0[n]), std::array::from_fn(|n| c1[n] - w1[n]), std::array::from_fn(|n| c1[n] + w1[n]), std::array::from_fn(|n| c0[n] + w0[n])];
            let n = cross(q[0], q[1], q[3]);
            let back = n[2] > 0.0;
            let n = if back { n.map(|v| -v) } else { n };
            let day = (-dot(n, norm(LIGHT.map(|v| -v)))).abs();
            let shine = (n[2].abs() * 0.35 + n[1].abs() * 0.80).powi(16);
            let tone = 0.08 + f * 0.17 + t0 * 0.18 + if back { 0.25 } else { 0.0 };
            let c = dim(ink(&l, tone), 0.12 + day * 0.68 + v * 0.35);
            let c = [c[0] + shine * 0.45, c[1] + shine * 0.45, c[2] + shine * 0.45];
            let s = q.map(|p| e.see(p));
            quads.push((s[0].2 + s[2].2, s.map(|p| (p.0, p.1)), c));
        }
    }
    quads.sort_by(|a, b| a.0.total_cmp(&b.0));
    for (z, p, c) in quads {
        let far = ((z * 0.5 - 0.66) * 2.0).clamp(0.25, 1.0);
        g.poly(&p, 0.96, true, |_, _| dim(c, far));
    }
}
