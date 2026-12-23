//! Фигуры: кольца, цветы, соты, многоугольники, дерево, поле магнита.

use super::pen::*;
use super::{Mem, Part};
use std::f32::consts::{PI, TAU};

fn inks(g: &G, a: f32, b: f32) -> Vec<C> { (0..=64).map(|i| g.pal(a + (b - a) * i as f32 / 64.0)).collect() }
#[inline(always)]
fn ink(l: &[C], t: f32) -> C { l[(t.clamp(0.0, 1.0) * 64.0) as usize] }
fn polar(g: &G, a: f32, r: f32) -> (f32, f32) { (g.cx + a.cos() * r, g.cy + a.sin() * r) }

pub fn geometry(g: &mut G, m: &mut Mem) {
    g.fade(0.35);
    m.turn += g.dt * (0.20 + g.mid * 0.9);
    let n = 9;
    let mut last: Vec<(f32, f32)> = Vec::new();
    for k in 0..n {
        let f = k as f32 / (n - 1) as f32;
        let sides = 3 + k;
        let v = g.group(f * 0.8, f * 0.8 + 0.12);
        let r = g.m * (0.07 + f * 0.36) * (1.0 + v * 0.24 + g.kick * 0.03);
        let a0 = m.turn * if k & 1 == 0 { 1.0 } else { -1.0 } * (1.4 - f) + f * 2.0;
        let pts: Vec<(f32, f32)> = (0..sides).map(|i| polar(g, a0 + i as f32 / sides as f32 * TAU, r)).collect();
        let c = g.pal(0.08 + f * 0.88);
        g.poly(&pts, 0.030 + v * 0.11, false, |_, _| c);
        g.neon(&pts, true, (0.45 + v * 0.7) * g.u, 0.45 + v * 0.7, |_| c);
        // вершины и нити к предыдущей фигуре
        for (i, p) in pts.iter().enumerate() {
            g.star(p.0, p.1, (0.8 + v * 1.8) * g.u, c, 0.6 + v * 0.6);
            if !last.is_empty() {
                let q = last[i % last.len()];
                g.line(p.0, p.1, q.0, q.1, 0.3 * g.u, c, 0.10 + v * 0.35);
            }
        }
        last = pts;
    }
    let c = g.pal(0.9);
    g.glow(g.cx, g.cy, g.m * 0.11, c, g.bass * 0.9);
}

pub fn flower(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.10 + g.mid * 0.45);
    let layers = 5;
    for k in 0..layers {
        let f = k as f32 / (layers - 1) as f32; // 0 — дальний, большой слой
        let petals = 9 - k;
        let v = g.group((1.0 - f) * 0.06 + f * 0.5, 0.18 + f * 0.62);
        let len = g.m * (0.46 - f * 0.26) * (0.42 + v * 0.75 + g.bass * 0.12);
        let turn = m.turn * if k & 1 == 0 { 1.0 } else { -0.7 } + f * 1.1;
        let (dark, light) = (g.pal(0.05 + f * 0.45), g.pal(0.35 + f * 0.65));
        for i in 0..petals {
            let a = turn + i as f32 / petals as f32 * TAU;
            let own = g.band((i as f32 + 0.5) / petals as f32 * 0.85);
            let l = len * (0.82 + own * 0.36);
            let wide = PI / petals as f32 * 0.92;
            let edge = |s: f32| -> Vec<(f32, f32)> { (0..=14).map(|j| {
                let q = j as f32 / 14.0;
                polar(g, a + s * wide * sin(q * PI).powf(0.75) * (1.0 - q * 0.35), l * q)
            }).collect() };
            let mut pts = edge(1.0);
            pts.extend(edge(-1.0).into_iter().rev());
            let (cx, cy) = (g.cx, g.cy);
            g.poly(&pts, 0.72, true, |x, y| { let q = ((x - cx).hypot(y - cy) / l).min(1.0); mix(dim(dark, 0.32), light, q * q * (0.55 + own * 0.5)) });
            g.trace(&pts, false, 0.45 * g.u, |t| dim(light, 0.30 + 0.75 * sin(t * PI) * (0.4 + own)));
            for s in [-0.45f32, 0.0, 0.45] {
                let v: Vec<(f32, f32)> = (1..=8).map(|j| { let q = j as f32 / 9.0; polar(g, a + s * wide * sin(q * PI), l * q * 0.94) }).collect();
                g.trace(&v, false, 0.3 * g.u, |t| dim(light, 0.30 * (1.0 - t)));
            }
        }
    }
    let c = g.pal(1.0);
    for i in 0..34 {
        // тычинки по золотому углу
        let (a, r) = (i as f32 * 2.399_963 + m.turn, g.m * 0.0075 * (i as f32).sqrt() * (1.0 + g.bass * 0.9));
        let p = polar(g, a, r);
        g.disc(p.0, p.1, (0.8 + g.high) * g.u, c, 0.9);
    }
    g.glow(g.cx, g.cy, g.m * 0.12, c, 0.15 + g.kick * 0.5);
}

pub fn hex(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let r = g.m * 0.092 / g.dens.sqrt();
    let (dx, dy) = (r * 3f32.sqrt(), r * 1.5);
    let (nx, ny) = ((g.cx / dx) as i32 + 1, (g.cy / dy) as i32 + 1);
    if g.beat { m.more.push(Part { life: 1.6, ..Default::default() }); }
    for p in &mut m.more { p.life -= g.dt; p.x += g.dt * g.m * 0.75; }
    m.more.retain(|p| p.life > 0.0);
    let want = ((2 * nx + 2) * (2 * ny + 1)) as usize;
    if m.a.len() != want { m.a = vec![0.0; want]; }
    let mut q = 0;
    for j in -ny..=ny {
        for i in -nx..=nx + 1 {
            let (x, y) = (g.cx + (i as f32 - if j & 1 != 0 { 0.5 } else { 0.0 }) * dx, g.cy + j as f32 * dy);
            let d = (x - g.cx).hypot(y - g.cy);
            let h = hash(i + 50, j + 50);
            let v = g.band((d / (g.cx.hypot(g.cy)) * 0.75 + h * 0.22).min(0.95));
            let wave: f32 = m.more.iter().map(|p| step(r * 1.5, 0.0, (d - p.x).abs()) * p.life * 0.5).sum();
            let s = &mut m.a[q];
            q += 1;
            *s += ((v * v * 1.25 + wave * g.punch) - *s) * (1.0 - (-g.dt * 13.0).exp());
            let k = *s;
            let c = g.pal(0.08 + (d / g.m * 0.55 + h * 0.18).min(0.55) + k * 0.35);
            let size = r * (0.90 + k * 0.06);
            let pts: Vec<(f32, f32)> = (0..6).map(|n| { let a = (n as f32 + 0.5) * PI / 3.0; (x + a.cos() * size, y + a.sin() * size) }).collect();
            g.poly(&pts, 0.95, true, |px, py| {
                let up = 0.5 - (py - y) / r * 0.45;
                let mid = 1.0 - ((px - x).hypot(py - y) / r).min(1.0);
                let l = 0.055 + k * (0.45 + mid * 0.65) + up * 0.05;
                [c[0] * l, c[1] * l, c[2] * l]
            });
            g.trace(&pts, true, 0.45 * g.u, |t| dim(mix(c, WHITE, 0.2), (0.12 + k * 0.85) * if t > 0.42 { 1.0 } else { 0.35 }));
        }
    }
}

pub fn pulse_ring(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.12 + g.mid * 0.4);
    let r0 = g.m * (0.245 + g.bass * 0.045 + g.kick * 0.012);
    let wide = g.m * (0.022 + g.level * 0.020);
    if g.beat { m.more.push(Part { x: r0, life: 1.0, ..Default::default() }); }
    let l = inks(g, 0.05, 1.0);
    for p in &mut m.more { p.x += g.dt * g.m * (0.10 + p.life * 0.32); p.life -= g.dt * 1.1; }
    m.more.retain(|p| p.life > 0.0);
    for p in &m.more {
        let c = ink(&l, 0.9 - p.life * 0.4);
        g.ring(g.cx, g.cy, p.x, (0.5 + p.life * 1.6) * g.u, c, p.life * p.life * 0.75 * g.punch.min(1.2));
        g.ring(g.cx, g.cy, p.x * 0.985, 5.0 * g.u, c, p.life * p.life * 0.08);
    }
    let n = g.many(120.0, 60, 220);
    if m.a.len() != n { m.a = vec![0.0; n]; }
    for i in 0..n {
        let f = i as f32 / n as f32;
        let e = (f * 2.0 - 1.0).abs();
        let v = g.band(e * 0.9);
        m.a[i] = (m.a[i] - g.dt * 0.45).max(v);
        let a = f * TAU + PI * 0.5;
        let r1 = r0 + wide * 1.5 + 3.0 * g.u;
        let (p, q, k) = (polar(g, a, r1), polar(g, a, r1 + v * g.m * 0.19), polar(g, a, r1 + 2.0 * g.u + m.a[i] * g.m * 0.19));
        let c = ink(&l, 0.2 + e * 0.7);
        g.line2(p.0, p.1, q.0, q.1, (PI * r1 / n as f32 * 0.50).max(0.5), dim(c, 0.45), c, 0.98);
        g.disc(k.0, k.1, 0.7 * g.u, c, 0.75);
        if i % 5 == 0 {
            let (a, b) = (polar(g, a + m.turn, r0 - wide * 1.8), polar(g, a + m.turn, r0 - wide * 1.8 - if i % 15 == 0 { 6.0 } else { 3.0 } * g.u));
            g.line(a.0, a.1, b.0, b.1, 0.35 * g.u, c, 0.40);
        }
    }
    // само кольцо: объёмная трубка с бегущим бликом
    let pts = g.loop_of(140, m.turn * 2.0, |_| r0);
    g.trace(&pts, true, wide, |t| dim(ink(&l, 0.25 + 0.5 * (t * 2.0 - 1.0).abs()), 0.75));
    g.trace(&pts, true, wide * 0.42, |t| dim(WHITE, 0.10 + 0.55 * sin(t * TAU).max(0.0).powi(4)));
    let c = ink(&l, 0.35);
    g.glow(g.cx, g.cy, r0 * 0.9, c, 0.08 + g.bass * 0.42);
}

pub fn spiral(g: &mut G, m: &mut Mem) {
    g.fade(0.22);
    m.turn += g.dt * (0.22 + g.bass * 0.8);
    let n = g.many(210.0, 90, 420);
    let l = inks(g, 0.02, 1.0);
    for i in 0..n {
        let f = i as f32 / n as f32;
        let v = g.band(f * 0.92);
        for arm in 0..2 {
            let a = f * TAU * 3.6 + m.turn + arm as f32 * PI;
            let r = g.m * (0.045 + f.powf(0.85) * 0.42);
            let long = (0.008 + v * 0.085) * g.m;
            let (p, q) = (polar(g, a, r), polar(g, a + 0.09 * v, r + long));
            let c = ink(&l, f * 0.75 + v * 0.25);
            g.line2(p.0, p.1, q.0, q.1, (0.45 + f * 0.65 + v * 0.7) * g.u, dim(c, 0.35), c, 0.25 + v * 0.85);
            if v > 0.45 { g.disc(q.0, q.1, (0.7 + v) * g.u, mix(c, WHITE, 0.4), v * 0.8); }
        }
    }
    let c = ink(&l, 0.95);
    g.glow(g.cx, g.cy, g.m * 0.07, c, 0.15 + g.bass);
}

pub fn beat_grid(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let s = (g.m / 6.5 / g.dens.sqrt()).max(8.0);
    let (nx, ny) = ((g.fw / s).round().max(3.0) as usize, (g.fh / s).round().max(3.0) as usize);
    let (cw, ch) = (g.fw / nx as f32, g.fh / ny as f32);
    if m.a.len() != nx * ny { m.a = vec![0.0; nx * ny]; m.b = vec![0.0; nx * ny]; }
    if g.beat {
        m.n = (m.n + 1) % 4;
        // удар: крест, шахматы, рамка или круг
        for i in 0..nx * ny {
            let (x, y) = (i % nx, i / nx);
            let (dx, dy) = ((x as f32 + 0.5 - nx as f32 * 0.5).abs(), (y as f32 + 0.5 - ny as f32 * 0.5).abs());
            let hit = match m.n { 0 => (x + y) % 2 == 0, 1 => dx < 1.0 || dy < 1.0, 2 => x == 0 || y == 0 || x == nx - 1 || y == ny - 1, _ => (dx.hypot(dy) - 2.0).abs() < 0.8 };
            if hit { m.a[i] = m.a[i].max(0.9 * g.punch.min(1.1)); m.b[i] = hash(i as i32, m.n + (g.t * 3.0) as i32); }
        }
    }
    for i in 0..nx * ny {
        let (x, y) = (i % nx, i / nx);
        let h = hash(x as i32 + 9, y as i32 + 4);
        let v = g.band(h * 0.9);
        m.a[i] = (m.a[i] * (-g.dt * 3.6).exp()).max(v * v * 0.95);
        let k = m.a[i];
        let c = g.pal((0.08 + h * 0.55 + m.b[i] * 0.30 + k * 0.1).min(1.0));
        let (x0, y0) = (x as f32 * cw + 1.2 * g.u, y as f32 * ch + 1.2 * g.u);
        let (x1, y1) = (x0 + cw - 2.4 * g.u, y0 + ch - 2.4 * g.u);
        g.slab(x0, y0, x1, y1, 3.2 * g.u, 0.96, true, |px, py| {
            let d = (px * px + (py * 2.0 - 1.0).powi(2)) * 0.5;
            let l = 0.045 + k * (1.05 - d * 0.72);
            let lip = step(0.90, 1.0, py) * (0.10 + k * 0.3);
            [c[0] * l + lip * 0.5, c[1] * l + lip * 0.5, c[2] * l + lip * 0.5]
        });
        if k > 0.25 { g.glow((x0 + x1) * 0.5, (y0 + y1) * 0.5, cw * 1.1, c, (k - 0.25) * 0.28); }
    }
}

pub fn orbits(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = 7;
    if m.a.len() != n { m.a = (0..n).map(|i| i as f32 * 1.9).collect(); }
    let squash = 0.46;
    // звёздный фон
    for i in 0..90 {
        let c = g.pal(0.9);
        let k = 0.10 + 0.35 * hash(i, 5) * (0.5 + 0.5 * sin(g.t * 1.5 + i as f32));
        g.disc(hash(i, 1) * g.fw, hash(i, 2) * g.fh, 0.5 * g.u, c, k * (0.4 + g.high));
    }
    let sun = g.m * (0.062 + g.bass * 0.030 + g.kick * 0.008);
    let (c0, c1) = (g.pal(0.75), g.pal(1.0));
    let mut bodies: Vec<(f32, usize, f32, f32)> = Vec::new();
    for i in 0..n {
        let f = i as f32 / (n - 1) as f32;
        let v = g.group(f * 0.85, f * 0.85 + 0.12);
        m.a[i] += g.dt * (0.95 - f * 0.68) * (0.5 + v * 3.0);
        let r = g.m * (0.135 + f * 0.40);
        let c = g.pal(0.10 + f * 0.8);
        let pts: Vec<(f32, f32)> = (0..90).map(|k| { let a = k as f32 / 90.0 * TAU; (g.cx + a.cos() * r, g.cy + a.sin() * r * squash) }).collect();
        let head = m.a[i].rem_euclid(TAU) / TAU;
        // след планеты ярче у неё самой
        g.trace(&pts, true, (0.35 + v * 0.5) * g.u, |t| dim(c, 0.14 + (0.35 + v) * (1.0 - (head - t).rem_euclid(1.0)).powi(5)));
        let (x, y) = (g.cx + m.a[i].cos() * r, g.cy + m.a[i].sin() * r * squash);
        bodies.push((m.a[i].sin(), i, x, y));
    }
    bodies.sort_by(|a, b| a.0.total_cmp(&b.0));
    let mut drawn = false;
    for (z, i, x, y) in bodies {
        if z > 0.0 && !drawn { drawn = true; star_body(g, sun, c0, c1); }
        let f = i as f32 / (n - 1) as f32;
        let v = g.group(f * 0.85, f * 0.85 + 0.12);
        let c = g.pal(0.10 + f * 0.8);
        let r = (3.0 + [0.6, 1.4, 1.8, 1.0, 4.6, 3.8, 2.6][i]) * g.u * (1.0 + z * 0.16 + v * 0.35);
        g.glow(x, y, r * 2.6, c, 0.10 + v * 0.55);
        let (lx, ly) = ((g.cx - x) / (g.cx - x).hypot(g.cy - y).max(1.0), (g.cy - y) / (g.cx - x).hypot(g.cy - y).max(1.0));
        planet_ball(g, x, y, r, (lx, ly), c, i as i32);
        if i == 5 {
            let pts: Vec<(f32, f32)> = (0..40).map(|k| { let a = k as f32 / 40.0 * TAU; (x + a.cos() * r * 1.9, y + a.sin() * r * 0.5 + a.cos() * r * 0.35) }).collect();
            g.trace(&pts, true, 0.7 * g.u, |t| dim(c, if t > 0.5 && !(0.55..0.95).contains(&t) || t <= 0.5 { 0.75 } else { 0.12 }));
        }
    }
    if !drawn { star_body(g, sun, c0, c1); }
}

fn star_body(g: &mut G, r: f32, c0: C, c1: C) {
    g.glow(g.cx, g.cy, r * 4.2, c0, 0.28 + g.bass * 0.6);
    for i in 0..26 {
        let a = i as f32 / 26.0 * TAU + g.t * 0.08;
        let v = g.band((i as f32 / 26.0 * 2.0 - 1.0).abs() * 0.8);
        let (p, q) = (polar(g, a, r * 1.05), polar(g, a, r * (1.25 + v * 1.7)));
        g.line2(p.0, p.1, q.0, q.1, 0.8 * g.u, dim(c0, 0.8), BLACK, 1.0);
    }
    g.round(g.cx, g.cy, r, 1.0, |d| mix(mix(c1, WHITE, 0.5), c0, d * d), true);
}

fn planet_ball(g: &mut G, x: f32, y: f32, r: f32, light: (f32, f32), c: C, seed: i32) {
    let (x0, y0) = ((x - r - 1.0).max(0.0) as usize, (y - r - 1.0).max(0.0) as usize);
    for j in y0..((y + r + 2.0).max(0.0) as usize).min(g.h) {
        for i in x0..((x + r + 2.0).max(0.0) as usize).min(g.w) {
            let (dx, dy) = ((i as f32 + 0.5 - x) / r, (j as f32 + 0.5 - y) / r);
            let d = (dx * dx + dy * dy).sqrt();
            let v = ((1.0 - d) * r + 0.5).clamp(0.0, 1.0);
            if v <= 0.0 { continue; }
            let up = (1.0 - d * d).max(0.0).sqrt();
            let day = (dx * light.0 + dy * light.1 + up * 0.35).max(0.0);
            let band = 0.75 + 0.25 * sin(dy * 9.0 + noise(dx * 3.0 + seed as f32, dy * 6.0) * 4.0);
            g.put(j * g.w + i, dim(c, 0.06 + day * band * 1.05), v);
        }
    }
}

pub fn mandala(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.08 + g.mid * 0.35);
    let fold = 12;
    let l = inks(g, 0.05, 1.0);
    for ring in 0..6 {
        let f = ring as f32 / 5.0;
        let v = g.group(f * 0.75, f * 0.75 + 0.16);
        let r = g.m * (0.075 + f * 0.33) * (1.0 + g.bass * 0.05);
        let turn = m.turn * if ring & 1 == 0 { 1.0 } else { -1.0 } * (1.3 - f * 0.6);
        let c = ink(&l, 0.1 + f * 0.85);
        let len = g.m * (0.045 + v * 0.095);
        for i in 0..fold {
            let a = turn + (i as f32 + if ring & 1 == 0 { 0.0 } else { 0.5 }) / fold as f32 * TAU;
            let half = PI / fold as f32 * 0.86;
            let leaf: Vec<(f32, f32)> = (0..=20).map(|j| {
                let q = j as f32 / 20.0;
                let s = q * 2.0 - 1.0;
                polar(g, a + s * half, r + len * (1.0 - s.abs().powf(1.6)))
            }).collect();
            let mut full = leaf.clone();
            full.push(polar(g, a, r - len * 0.35));
            g.poly(&full, 0.06 + v * 0.34, false, |_, _| c);
            g.trace(&leaf, false, 0.55 * g.u, |t| dim(mix(c, WHITE, 0.2), (0.35 + v * 0.8) * (0.5 + 0.5 * sin(t * PI))));
            let tip = polar(g, a, r + len * 1.12);
            g.star(tip.0, tip.1, (0.6 + v * 1.5) * g.u, c, 0.45 + v * 0.7);
            let (p, q) = (polar(g, a, r + len * 0.15), polar(g, a, r + len * 0.78));
            g.line2(p.0, p.1, q.0, q.1, 0.4 * g.u, dim(c, 0.2), c, 0.6);
            for s in [-0.5f32, 0.5] { let d = polar(g, a + s * half, r + len * 0.30); g.disc(d.0, d.1, 0.8 * g.u, c, 0.35 + v * 0.6); }
        }
        g.ring(g.cx, g.cy, r, 0.35 * g.u, c, 0.30 + v * 0.4);
        g.ring(g.cx, g.cy, r - 2.6 * g.u, 0.25 * g.u, c, 0.20);
    }
    let c = ink(&l, 1.0);
    g.round(g.cx, g.cy, g.m * (0.026 + g.bass * 0.022), 0.95, |d| dim(mix(WHITE, c, d), 1.0 - d * 0.4), false);
    g.glow(g.cx, g.cy, g.m * 0.13, c, 0.12 + g.kick * 0.5);
}

pub fn radar(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let r = g.m * 0.46;
    let c = if g.own { hex_c(0x3DFF8B) } else { g.pal(0.6) };
    m.turn = (m.turn + g.dt * (1.5 + g.level * 0.8)).rem_euclid(TAU);
    let n = 120;
    if m.a.len() != n * 5 { m.a = vec![0.0; n * 5]; m.b = vec![0.0; n * 5]; }
    // луч «записывает» то, что слышит в этот миг
    let at = (m.turn / TAU * n as f32) as usize % n;
    for k in 0..5 { let v = g.group(k as f32 * 0.17, k as f32 * 0.17 + 0.15); m.a[at * 5 + k] = v; m.b[at * 5 + k] = 1.0; }
    g.plate(g.cx, g.cy, r, dim(c, 0.045), 0.9);
    // хвост луча
    let (cx, cy, turn) = (g.cx, g.cy, m.turn);
    let (tx, ty) = (cos(turn), sin(turn));
    g.rows(|g, y, line| {
        let dy = y as f32 + 0.5 - cy;
        let half = r * r - dy * dy;
        if half <= 0.0 { return; }
        let half = half.sqrt();
        for x in (cx - half).max(0.0) as usize..((cx + half) as usize + 1).min(g.w) {
            let dx = x as f32 + 0.5 - cx;
            // впереди луча и далеко позади темно: угол там считать незачем
            if dx * tx + dy * ty < 0.0 && dx * -ty + dy * tx > 0.0 { continue; }
            let d = (dx * dx + dy * dy).sqrt();
            if d > r { continue; }
            let k = (1.0 - (turn - dy.atan2(dx)).rem_euclid(TAU) / 1.9).max(0.0);
            let k = k * k * 0.34 * (0.6 + 0.4 * d / r);
            for n in 0..3 { line[x][n] += c[n] * k; }
        }
    });
    for k in 1..=4 { g.ring(g.cx, g.cy, r * k as f32 / 4.0, 0.4 * g.u, c, if k == 4 { 0.7 } else { 0.22 }); }
    for i in 0..12 { let a = i as f32 / 12.0 * TAU; let (p, q) = (polar(g, a, r * 0.03), polar(g, a, r)); g.line(p.0, p.1, q.0, q.1, 0.3 * g.u, c, if i % 3 == 0 { 0.20 } else { 0.08 }); }
    for i in 0..120 { let a = i as f32 / 120.0 * TAU; let (p, q) = (polar(g, a, r), polar(g, a, r - if i % 10 == 0 { 6.0 } else { 2.5 } * g.u)); g.line(p.0, p.1, q.0, q.1, 0.35 * g.u, c, 0.45); }
    for i in 0..n { for k in 0..5 {
        let j = i * 5 + k;
        m.b[j] = (m.b[j] - g.dt * 0.27).max(0.0);
        let (v, age) = (m.a[j], m.b[j]);
        if v < 0.10 || age <= 0.0 { continue; }
        let a = (i as f32 + 0.5) / n as f32 * TAU;
        let p = polar(g, a, r * (0.16 + k as f32 * 0.19) + v * r * 0.10);
        let hot = mix(c, WHITE, age * 0.4);
        g.star(p.0, p.1, (0.6 + v * 2.2) * g.u, hot, age * age * (0.25 + v));
    } }
    let q = polar(g, m.turn, r);
    g.line2(g.cx, g.cy, q.0, q.1, 0.9 * g.u, c, mix(c, WHITE, 0.4), 0.95);
    g.star(g.cx, g.cy, 1.8 * g.u, c, 0.9);
}
fn hex_c(v: u32) -> C { super::pen::hex(v) }

pub fn polygons(g: &mut G, m: &mut Mem) {
    let k = g.dt * 60.0;
    g.echo(1.0 + 0.012 * k * (0.4 + g.bass * 1.6), 0.003 * k, 0.80);
    m.turn += g.dt * (0.25 + g.mid * 1.1);
    for (i, sides) in [3usize, 4, 6, 8].into_iter().enumerate() {
        let f = i as f32 / 3.0;
        let v = g.group(f * 0.7, f * 0.7 + 0.2);
        let r = g.m * (0.10 + f * 0.27) * (1.0 + v * 0.30);
        let a0 = m.turn * [1.3, -1.0, 0.7, -0.5][i];
        let c = g.pal(0.12 + f * 0.8);
        // рёбра выгибает звуком
        let per = 14;
        let pts: Vec<(f32, f32)> = (0..sides * per).map(|j| {
            let (s, q) = (j / per, (j % per) as f32 / per as f32);
            let (a, b) = (a0 + s as f32 / sides as f32 * TAU, a0 + (s + 1) as f32 / sides as f32 * TAU);
            let (p, e) = (polar(g, a, r), polar(g, b, r));
            let (x, y) = (p.0 + (e.0 - p.0) * q, p.1 + (e.1 - p.1) * q);
            let push = 1.0 + sin(q * PI) * g.wav(q) * 0.16;
            (g.cx + (x - g.cx) * push, g.cy + (y - g.cy) * push)
        }).collect();
        g.poly(&pts, 0.018 + v * 0.06, false, |_, _| c);
        g.neon(&pts, true, (0.6 + v * 0.8) * g.u, 0.28 + v * 0.5, |_| c);
        for s in 0..sides { let p = pts[s * per]; g.star(p.0, p.1, (1.0 + v * 1.6) * g.u, c, 0.35 + v * 0.5); }
    }
    let c = g.pal(0.95);
    g.glow(g.cx, g.cy, g.m * 0.07, c, g.bass * 0.35);
}

/// Дерево растёт из ветвей, листья качает звук, на ударе летят лепестки.
pub fn tree(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let (root, wood, leaf) = ((g.cx, g.fh * 0.96), g.pal(0.18), [g.pal(0.45), g.pal(0.7), g.pal(0.98)]);
    let sky = g.pal(0.35);
    g.glow(g.cx, g.fh * 0.42, g.m * 0.62, sky, 0.07 + g.bass * 0.17);
    m.turn += g.dt * (0.6 + g.level);
    let mut stack = vec![(root.0, root.1, -PI * 0.5, g.fh * 0.225, 5.4 * g.u, 0i32, 1i32)];
    let mut tips: Vec<(f32, f32, i32)> = Vec::new();
    while let Some((x, y, a, len, r, depth, id)) = stack.pop() {
        let h = hash(id, depth);
        let v = g.band((h * 0.6 + depth as f32 * 0.06).min(0.9));
        let sway = (sin(m.turn * 0.9 + depth as f32 * 0.7 + h * 3.0) * 0.022 + (v - 0.2) * 0.09 * if h > 0.5 { 1.0 } else { -1.0 }) * depth as f32 * 0.55;
        let a = a + sway;
        let (x1, y1) = (x + a.cos() * len, y + a.sin() * len);
        let lift = 0.30 + depth as f32 * 0.09 + v * 0.45;
        g.stick(x, y, x1, y1, r, dim(wood, lift * 0.75), 1.0);
        g.line(x - r * 0.4, y, x1 - r * 0.3, y1, (r * 0.22).max(0.3), wood, 0.22 + v * 0.5);
        if depth >= 7 || len < 3.5 * g.u { tips.push((x1, y1, id)); continue; }
        if depth >= 5 { tips.push((x1, y1, id.wrapping_mul(7) + 3)); }
        let open = 0.30 + h * 0.24 + g.bass * 0.05;
        stack.push((x1, y1, a - open, len * (0.74 + h * 0.10), r * 0.66, depth + 1, id * 2));
        stack.push((x1, y1, a + open * (0.75 + h * 0.4), len * (0.70 + h * 0.13), r * 0.62, depth + 1, id * 2 + 1));
    }
    for &(x, y, id) in &tips {
        let h = hash(id, 77);
        let v = g.band(h * 0.9);
        let c = leaf[(id & 0x7FFF_FFFF) as usize % 3];
        g.glow(x, y, (3.2 + v * 6.5) * g.u, c, 0.16 + v * 0.42);
        g.disc(x, y, (0.8 + v * 1.5) * g.u, mix(c, WHITE, 0.25), 0.5 + v * 0.7);
    }
    if g.beat && !tips.is_empty() {
        for _ in 0..(10.0 * g.punch) as usize {
            let i = (g.rnd() * tips.len() as f32) as usize % tips.len();
            let (vx, vy, tone, own) = (g.any() * 14.0, g.rnd() * -10.0, g.rnd(), g.rnd() * 6.0);
            m.parts.push(Part { x: tips[i].0, y: tips[i].1, vx, vy, life: 4.0, tone, own, ..Default::default() });
        }
    }
    for p in &mut m.parts {
        p.life -= g.dt;
        p.vy += 9.0 * g.dt;
        p.x += (p.vx + sin(p.own + p.life * 3.0) * 16.0) * g.dt * g.u;
        p.y += p.vy * g.dt * g.u;
    }
    let floor = root.1;
    m.parts.retain(|p| p.life > 0.0 && p.y < floor);
    if m.parts.len() > 260 { m.parts.drain(..60); }
    for p in &m.parts {
        let c = leaf[(p.tone * 2.99) as usize];
        let a = p.own + p.life * 2.0;
        g.line(p.x, p.y, p.x + a.cos() * 3.0 * g.u, p.y + a.sin() * 1.6 * g.u, 0.9 * g.u, c, p.life.min(1.0) * 0.85);
    }
    g.slab(0.0, floor, g.fw, floor + 0.8 * g.u, 0.0, 0.5, false, |x, _| dim(wood, 1.0 - x * x));
    // корни отражаются в земле
    g.slab(0.0, floor, g.fw, g.fh, 0.0, 0.25, false, |x, y| dim(sky, (1.0 - x * x) * y * 0.6));
}

/// Железные опилки вокруг двух полюсов, которые качает бас.
pub fn magnet(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (0.25 + g.mid * 0.9);
    let gap = g.fw.min(g.fh * 1.9) * (0.20 + g.bass * 0.05);
    let (dx, dy) = (m.turn.cos() * gap, m.turn.sin() * gap * 0.62);
    let poles = [(g.cx + dx, g.cy + dy, 1.0f32), (g.cx - dx, g.cy - dy, -1.0)];
    let s = (g.m / 25.0 / g.dens.sqrt()).max(4.0);
    let field = |x: f32, y: f32| {
        let (mut fx, mut fy) = (0.0f32, 0.0f32);
        for p in poles {
            let (ex, ey) = (x - p.0, y - p.1);
            let q = p.2 / (ex * ex + ey * ey + 30.0);
            let r = 1.0 / (ex * ex + ey * ey + 30.0).sqrt();
            fx += ex * q * r; fy += ey * q * r;
        }
        (fx, fy)
    };
    let (nx, ny) = ((g.fw / s) as i32 + 1, (g.fh / s) as i32 + 1);
    for j in 0..ny { for i in 0..nx {
        let h = hash(i, j);
        let (x, y) = ((i as f32 + 0.5 + (h - 0.5) * 0.7) * s, (j as f32 + 0.5 + (hash(j, i + 9) - 0.5) * 0.7) * s);
        let (fx, fy) = field(x, y);
        let f = fx.hypot(fy);
        let k = (f * g.m * g.m * 0.16).min(1.0).powf(0.45);
        let near = poles.iter().map(|p| (x - p.0).hypot(y - p.1)).fold(f32::MAX, f32::min) / g.m;
        // волны расходятся от полюсов вместе со звуком
        let v = g.band((near * 1.3).min(0.92));
        let wave = 0.5 + 0.5 * sin(near * 30.0 - g.t * 7.0);
        let (ux, uy) = (fx / f.max(1e-12), fy / f.max(1e-12));
        let l = s * (0.24 + v * 0.55) * (0.55 + k);
        let c = g.pal(0.08 + near * 0.8 + v * 0.3);
        g.line2(x - ux * l, y - uy * l, x + ux * l, y + uy * l, (0.38 + v * 0.75) * g.u, dim(c, 0.35), mix(c, WHITE, v * 0.35), 0.13 + k * 0.26 + v * (0.55 + wave * 0.6));
    } }
    // несколько непрерывных силовых линий
    for k in 0..14 {
        let a = k as f32 / 14.0 * TAU;
        let (mut x, mut y) = (poles[0].0 + a.cos() * 9.0 * g.u, poles[0].1 + a.sin() * 9.0 * g.u);
        let mut pts = vec![(x, y)];
        for _ in 0..90 {
            let (fx, fy) = field(x, y);
            let f = fx.hypot(fy).max(1e-12);
            x += fx / f * 6.0 * g.u; y += fy / f * 6.0 * g.u;
            pts.push((x, y));
            if (x - poles[1].0).hypot(y - poles[1].1) < 9.0 * g.u || x < -60.0 || y < -60.0 || x > g.fw + 60.0 || y > g.fh + 60.0 { break; }
        }
        let c = g.pal(0.75);
        let flow = g.t * 1.6;
        g.trace(&pts, false, 0.5 * g.u, |t| dim(c, 0.09 + 0.40 * sin(t * 22.0 - flow * 4.0).max(0.0).powi(6)));
    }
    for (i, p) in poles.iter().enumerate() {
        let c = g.pal(if i == 0 { 0.95 } else { 0.30 });
        g.glow(p.0, p.1, g.m * (0.10 + g.bass * 0.10), c, 0.35 + g.kick * 0.6);
        g.round(p.0, p.1, 5.5 * g.u * (1.0 + g.bass * 0.4), 1.0, |d| mix(WHITE, c, d.sqrt()), true);
        let (r, w) = (3.0 * g.u, 0.8 * g.u);
        g.stick(p.0 - r, p.1, p.0 + r, p.1, w, [0.05; 3], 0.8);
        if i == 0 { g.stick(p.0, p.1 - r, p.0, p.1 + r, w, [0.05; 3], 0.8); }
    }
}

/// Одуванчик: пушинки держатся на лучах, удар срывает их ветром.
pub fn dandelion(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.clock += g.dt;
    let n = g.many(150.0, 70, 260);
    let sway = sin(g.t * 0.6) * 0.03 + (g.bass - 0.3) * 0.03;
    let (hx, hy) = (g.cx - g.m * 0.05 + sway * g.fh, g.fh * 0.43);
    let stem: Vec<(f32, f32)> = (0..=20).map(|i| { let q = i as f32 / 20.0; (g.cx - g.m * 0.05 + sway * g.fh * (1.0 - q).powf(1.4) + sin(q * 2.0) * g.m * 0.03, hy + (g.fh - hy) * q) }).collect();
    let (green, soft, tip) = (g.pal(0.22), g.pal(0.62), g.pal(0.95));
    g.trace(&stem, false, 1.7 * g.u, |t| dim(green, 0.55 + 0.3 * (1.0 - t)));
    g.glow(hx, hy, g.m * 0.42, soft, 0.05 + g.level * 0.16);
    if m.a.len() != n { m.a = vec![1.0; n]; }
    if g.beat {
        for _ in 0..(5.0 * g.punch) as usize {
            let i = (g.rnd() * n as f32) as usize % n;
            if m.a[i] < 0.9 { continue; }
            m.a[i] = 0.0;
            let p = seed(i, n);
            let (e, r) = (g.eye(g.t * 0.12, 0.35, 3.0, 1.0), 0.30f32);
            let (x, y, _) = e.see([p[0] * r, p[1] * r, p[2] * r]);
            let (vx, vy, own) = (22.0 + g.rnd() * 30.0, -6.0 - g.rnd() * 14.0, g.rnd() * TAU);
            m.parts.push(Part { x: x + hx - g.cx, y: y + hy - g.cy, vx, vy, life: 7.0, own, ..Default::default() });
        }
    }
    let e = g.eye(g.t * 0.12, 0.35, 3.0, 1.0);
    let (ox, oy) = (hx - g.cx, hy - g.cy);
    let (kx, ky, _) = e.see([0.0; 3]);
    for i in 0..n {
        m.a[i] = (m.a[i] + g.dt * 0.16).min(1.0); // вырастает заново
        let grow = m.a[i];
        let d = seed(i, n);
        let v = g.band((i as f32 / n as f32 * 0.9).fract());
        let r = (0.235 + v * 0.13) * grow;
        let (x, y, k) = e.see([d[0] * r, d[1] * r, d[2] * r]);
        let near = ((k - 0.88) * 3.6).clamp(0.12, 1.0);
        g.line2(kx + ox, ky + oy, x + ox, y + oy, 0.33 * g.u, dim(green, 0.5), soft, 0.35 * near);
        pappus(g, x + ox, y + oy, (d[0], d[1]), (3.6 + v * 4.6) * g.u * k * grow, mix(soft, tip, v), near * (0.30 + v * 0.75));
    }
    g.round(kx + ox, ky + oy, 5.0 * g.u, 1.0, |d| dim(green, 1.0 - d * 0.6), true);
    for p in &mut m.parts {
        p.life -= g.dt;
        p.x += (p.vx + sin(p.own + g.t * 1.4) * 12.0 + g.level * 26.0) * g.dt * g.u;
        p.y += (p.vy + cos(p.own + g.t) * 10.0) * g.dt * g.u;
    }
    let w = g.fw + 30.0;
    m.parts.retain(|p| p.life > 0.0 && p.x < w && p.y > -20.0);
    for p in &m.parts {
        let a = sin(p.own + g.t * 1.2) * 0.5 - 1.2;
        g.line(p.x, p.y, p.x - a.cos() * 7.0 * g.u, p.y - a.sin() * 7.0 * g.u, 0.35 * g.u, soft, 0.5);
        g.disc(p.x - a.cos() * 7.0 * g.u, p.y - a.sin() * 7.0 * g.u, 0.8 * g.u, green, 0.9);
        pappus(g, p.x, p.y, (a.cos(), a.sin()), 6.0 * g.u, tip, p.life.min(1.0) * 0.75);
    }
}
fn seed(i: usize, n: usize) -> [f32; 3] {
    let y = 1.0 - 2.0 * (i as f32 + 0.5) / n as f32;
    let (r, a) = ((1.0 - y * y).sqrt(), i as f32 * 2.399_963);
    [a.cos() * r, y, a.sin() * r]
}
fn pappus(g: &mut G, x: f32, y: f32, dir: (f32, f32), r: f32, c: C, a: f32) {
    let base = dir.1.atan2(dir.0);
    for k in -3..=3 {
        let b = base + k as f32 * 0.36;
        g.line2(x, y, x + b.cos() * r, y + b.sin() * r, 0.3 * g.u, c, dim(c, 0.5), a);
    }
    g.disc(x, y, 0.6 * g.u, WHITE, a);
}
