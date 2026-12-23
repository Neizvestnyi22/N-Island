//! Спектр столбиками во всех видах.

use super::pen::*;
use super::{Mem, Part};
use std::f32::consts::{PI, TAU};

/// Стеклянный столбик: цвет снизу вверх, блик слева, светлая кромка.
fn glassy(g: &mut G, x0: f32, top: f32, x1: f32, base: f32, full: f32, a: f32, lo: f32, hi: f32) {
    let r = (x1 - x0) * 0.32;
    let h = (base - top).max(1.0);
    let cols: Vec<C> = (0..33).map(|i| g.pal(lo + (hi - lo) * i as f32 / 32.0)).collect();
    g.slab(x0, top, x1, base, r, a, true, |x, y| {
        let up = y * h / full;
        let c = cols[(up.clamp(0.0, 1.0) * 32.0) as usize];
        let gloss = step(0.42, 0.0, (x + 0.42).abs()) * 0.20;
        let lip = step(3.0, 0.0, (1.0 - y) * h) * 0.45;
        let body = 0.62 + 0.38 * y;
        [c[0] * body + gloss + lip, c[1] * body + gloss + lip, c[2] * body + gloss + lip]
    });
}

pub fn bars(g: &mut G, _: &mut Mem) {
    g.fade(0.0);
    let n = g.many(g.fw / 9.0, 12, 72);
    let (floor, full) = (g.fh * 0.86, g.fh * 0.80);
    let pitch = g.fw / n as f32;
    let gap = pitch * 0.13;
    for k in 1..5 {
        let y = floor - full * k as f32 / 4.0;
        let c = g.pal(0.4);
        for i in 0..(g.fw / (6.0 * g.u)) as usize { g.disc(i as f32 * 6.0 * g.u, y, 0.4 * g.u, c, 0.16); }
    }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let (v, p) = (g.band(u), g.peak(u));
        let (x0, x1) = (i as f32 * pitch + gap, (i + 1) as f32 * pitch - gap);
        let top = floor - (v * full).max(1.5);
        glassy(g, x0, top, x1, floor, full, 0.96, 0.10, 0.92);
        // падающий пик и его короткий шлейф
        let py = floor - p * full - 4.0 * g.u;
        let c = g.pal(0.98);
        g.slab(x0, py - 1.6 * g.u, x1, py, g.u, 1.0, false, |_, _| c);
        if p - v > 0.03 { g.slab(x0, py, x1, top, 0.0, 0.10, false, |_, y| dim(c, y * y)); }
        // отражение в полу
        let deep = (v * full * 0.42).min(g.fh - floor);
        let low = g.pal(0.22 + v * 0.3);
        g.slab(x0, floor + 1.5 * g.u, x1, floor + 1.5 * g.u + deep, 0.0, 0.34, false, |_, y| dim(low, y * y));
    }
    let c = g.pal(0.8);
    let a = 0.25 + g.kick * 0.5;
    g.slab(0.0, floor, g.fw, floor + g.u, 0.0, a, false, |x, _| dim(c, 1.0 - x * x));
}

pub fn bars_wave(g: &mut G, _: &mut Mem) {
    g.fade(0.0);
    let n = g.many(g.fw / 6.0, 24, 110);
    let (base, full) = (g.fh * 0.70, g.fh * 0.60);
    let pitch = g.fw / n as f32;
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(u);
        let (x0, x1) = (i as f32 * pitch + pitch * 0.12, (i + 1) as f32 * pitch - pitch * 0.12);
        glassy(g, x0, base - (v * full).max(1.0), x1, base, full, 0.92, 0.12, 0.85);
        // отражение дрожит, как в воде
        let deep = v * full * 0.5;
        let c = g.pal(0.18 + v * 0.35);
        let (t, x) = (g.t, x0);
        g.slab(x0, base + g.u, x1, base + g.u + deep, 0.0, 0.5, false, |_, y| dim(c, y * y * (0.65 + 0.35 * sin(y * 26.0 + t * 4.0 + x * 0.05))));
    }
    let a: Vec<(f32, f32)> = (0..=160).map(|i| { let u = i as f32 / 160.0; (u * g.fw, g.fh * 0.26 - g.wav(u) * g.fh * 0.19 * (0.35 + 0.65 * sin(u * PI))) }).collect();
    let b: Vec<(f32, f32)> = (0..=160).map(|i| { let u = i as f32 / 160.0; (u * g.fw, g.fh * 0.26 + g.wav(1.0 - u) * g.fh * 0.12 * sin(u * PI)) }).collect();
    let lut: Vec<C> = (0..=32).map(|i| g.pal(0.45 + i as f32 / 32.0 * 0.55)).collect();
    g.trace(&b, false, 0.7 * g.u, |t| dim(lut[(t * 32.0) as usize], 0.35));
    g.neon(&a, false, 1.1 * g.u, 0.95, |t| lut[(t * 32.0) as usize]);
    let c = g.pal(0.7);
    g.slab(0.0, base, g.fw, base + g.u, 0.0, 0.4, false, |x, _| dim(c, 1.0 - x * x));
}

/// Шкала музыкального центра: сегменты, погашенные тоже видно.
pub fn leds(g: &mut G, _: &mut Mem) {
    g.fade(0.0);
    let cols = g.many(g.fw / 15.0, 10, 36);
    let rows = ((g.fh / 9.0) as usize).clamp(8, 20);
    let (cw, ch) = (g.fw / cols as f32, g.fh * 0.96 / rows as f32);
    for c in 0..cols {
        let u = (c as f32 + 0.5) / cols as f32;
        let lit = g.band(u) * rows as f32;
        let top = (g.peak(u) * rows as f32).round() as i32 - 1;
        for r in 0..rows {
            let f = r as f32 / (rows - 1) as f32;
            let ink = if g.own { hex(if f < 0.6 { 0x30D158 } else if f < 0.84 { 0xFFD60A } else { 0xFF453A }) } else { g.pal(0.18 + 0.82 * f) };
            // верхний сегмент загорается не сразу, а по мере громкости
            let on = (lit - r as f32).clamp(0.0, 1.0).max(if r as i32 == top { 0.95 } else { 0.0 });
            let (x0, y1) = (c as f32 * cw + cw * 0.12, g.fh * 0.98 - r as f32 * ch - ch * 0.16);
            let (x1, y0) = (x0 + cw * 0.76, y1 - ch * 0.68);
            g.slab(x0, y0, x1, y1, ch * 0.22, 0.9, true, |x, y| {
                let lens = 1.0 - 0.35 * x * x;
                let edge = step(0.55, 1.0, y) * 0.10;
                let k = 0.07 + on * 1.02 * lens;
                [ink[0] * k + edge * (0.2 + on), ink[1] * k + edge * (0.2 + on), ink[2] * k + edge * (0.2 + on)]
            });
        }
    }
}

pub fn radial(g: &mut G, m: &mut Mem) {
    g.fade(0.28);
    let n = g.many(84.0, 40, 150);
    let r0 = g.m * 0.205 * (1.0 + g.level * 0.10 + g.kick * 0.04);
    let far = g.m * 0.27;
    m.turn += g.dt * (0.05 + g.bass * 0.35);
    let thick = (PI * r0 / n as f32 * 0.56).max(0.6);
    if m.a.len() != n { m.a = vec![0.0; n]; }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(u * 0.94);
        m.a[i] = (m.a[i] - g.dt * 0.55).max(v);
        let (c0, c1) = (g.pal(0.18 + u * 0.35), g.pal(0.55 + u * 0.45));
        for s in [1.0, -1.0] {
            let a = PI * 0.5 + s * u * PI + m.turn;
            let (ca, sa) = (a.cos(), a.sin());
            let at = |r: f32| (g.cx + ca * r, g.cy + sa * r);
            let (p, q) = (at(r0 + 3.0 * g.u), at(r0 + 3.0 * g.u + v * far));
            let e = at(r0 + 6.0 * g.u + m.a[i] * far);
            let (i0, i1) = (at(r0 - 3.0 * g.u), at(r0 - 3.0 * g.u - v * r0 * 0.42));
            g.line2(p.0, p.1, q.0, q.1, thick, c0, c1, 0.95);
            g.line2(i0.0, i0.1, i1.0, i1.1, thick * 0.6, c1, c0, 0.40);
            g.disc(e.0, e.1, thick * 0.8, c1, 0.9);
        }
    }
    let c = g.pal(0.7);
    g.ring(g.cx, g.cy, r0, 0.9 * g.u, c, 0.9);
    g.ring(g.cx, g.cy, r0 + far + 12.0 * g.u, 0.35 * g.u, c, 0.22);
    for i in 0..72 {
        let a = i as f32 / 72.0 * TAU - m.turn * 0.6;
        let (r, k) = (r0 + far + 12.0 * g.u, if i % 6 == 0 { 5.0 } else { 2.2 });
        g.line(g.cx + a.cos() * r, g.cy + a.sin() * r, g.cx + a.cos() * (r + k * g.u), g.cy + a.sin() * (r + k * g.u), 0.35 * g.u, c, 0.42);
    }
    let (b, k) = (g.pal(0.35), g.bass);
    g.glow(g.cx, g.cy, r0 * 0.95, b, 0.18 + k * 0.7 + g.kick * 0.25);
    g.glow(g.cx, g.cy, r0 * 0.35, WHITE, k * 0.5);
}

pub fn spectrogram(g: &mut G, m: &mut Mem) {
    // история хранится столбцами: новый — справа
    m.clock += g.dt * 60.0;
    while m.clock >= 1.0 {
        m.clock -= 1.0;
        m.hist.push_back(g.now());
    }
    let cols = (g.fw * 0.5) as usize;
    while m.hist.len() > cols { m.hist.pop_front(); }
    g.fade(0.0);
    let edge = g.fw * 0.94;
    let lut: Vec<C> = (0..=64).map(|i| { let v = i as f32 / 64.0; dim(g.pal(0.05 + v * 0.95), v.powf(1.35) * 1.25) }).collect();
    let per = edge / cols as f32;
    let rows: Vec<f32> = (0..g.h).map(|y| 1.0 - y as f32 / (g.fh - 1.0)).collect();
    for x in 0..edge as usize {
        let f = m.hist.len() as f32 - 1.0 - (edge - x as f32) / per;
        if f < 0.0 { continue; }
        let row = m.hist[f as usize];
        let old = 0.55 + 0.45 * x as f32 / edge;
        for (y, &u) in rows.iter().enumerate() {
            // тонкие полосы: видно отдельные ноты
            let fine = 0.72 + 0.28 * cos(u * 60.0 * TAU);
            let v = G::was(&row, u) * fine;
            if v > 0.02 { g.lit(y * g.w + x, lut[(v * 64.0) as usize], old); }
        }
    }
    let c = g.pal(0.9);
    for k in 1..8 {
        let y = g.fh * k as f32 / 8.0;
        g.line(0.0, y, edge, y, 0.3 * g.u, c, 0.10);
    }
    // живой спектр справа
    let n = 64;
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let (v, y) = (g.band(u), g.fh * (1.0 - u));
        let c = g.pal(0.3 + v * 0.7);
        g.line(edge + 2.0 * g.u, y, edge + 2.0 * g.u + v * g.fw * 0.055, y, (g.fh / n as f32 * 0.32).max(0.5), c, 0.95);
    }
    g.line(edge, 0.0, edge, g.fh, 0.5 * g.u, c, 0.5 + g.kick * 0.5);
}

pub fn classic(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(g.fw / 7.0, 16, 120);
    let pitch = g.fw / n as f32;
    let cell = (g.fh / 46.0).max(2.0);
    if m.a.len() != n { (m.a, m.b) = (vec![0.0; n], vec![0.0; n]); }
    let ink = |g: &G, f: f32| if g.own {
        if f < 0.5 { mix(hex(0x0A7A18), hex(0x4CE030), f * 2.0) } else if f < 0.78 { mix(hex(0x4CE030), hex(0xFFE030), (f - 0.5) / 0.28) } else { mix(hex(0xFFE030), hex(0xFF2A18), (f - 0.78) / 0.22) }
    } else { g.pal(0.12 + 0.88 * f) };
    let rows: Vec<C> = (0..=46).map(|i| ink(g, i as f32 / 46.0)).collect();
    // тёмная сетка дисплея
    for y in (0..g.h).step_by((cell * 2.0) as usize) {
        for x in 0..(g.fw / (pitch * 0.5)) as usize {
            let i = y * g.w + ((x as f32 * pitch * 0.5) as usize).min(g.w - 1);
            g.lit(i, rows[14], 0.10);
        }
    }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(u);
        // точка пика висит и падает с ускорением
        if v >= m.a[i] { m.a[i] = v; m.b[i] = 0.0; } else { m.b[i] += g.dt * 1.5; m.a[i] = (m.a[i] - m.b[i] * g.dt).max(v); }
        let (x0, x1) = (i as f32 * pitch + pitch * 0.10, (i + 1) as f32 * pitch - pitch * 0.10);
        let lit = (v * g.fh / cell) as usize;
        for r in 0..lit {
            let (y1, c) = (g.fh - r as f32 * cell, rows[(r * 46 / (g.fh / cell) as usize).min(46)]);
            g.slab(x0, y1 - cell * 0.78, x1, y1, 0.0, 1.0, true, |x, _| dim(c, 1.0 - 0.28 * x * x - 0.12 * x));
        }
        let py = g.fh - m.a[i] * g.fh - cell;
        let c = if g.own { hex(0xD8E4E0) } else { g.pal(1.0) };
        g.slab(x0, py, x1, py + cell * 0.6, 0.0, 1.0, false, |_, _| c);
    }
}

/// Кадры маленьких картинок: 1 — точка горит.
const INVADER: [[u16; 8]; 2] = [
    [0b00100000100, 0b00010001000, 0b00111111100, 0b01101110110, 0b11111111111, 0b10111111101, 0b10100000101, 0b00011011000],
    [0b00100000100, 0b10010001001, 0b10111111101, 0b11101110111, 0b11111111111, 0b01111111110, 0b00100000100, 0b01000000010],
];

pub fn pixel(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let s = (g.fh / 34.0).round().max(2.0);
    let (cols, rows) = ((g.fw / s) as i32, (g.fh / s) as i32);
    let cell = |g: &mut G, x: i32, y: i32, c: C, a: f32| {
        let (x, y) = (x as f32 * s, y as f32 * s);
        let b = (1.0 / s).min(0.3) * 2.0;
        g.slab(x, y, x + s - 0.6, y + s - 0.6, 0.0, a, true, |px, py| {
            let hi = if py > 1.0 - b * 0.7 || px < -1.0 + b { 0.22 } else if py < b * 0.7 || px > 1.0 - b { -0.22 } else { 0.0 };
            c.map(|v| (v + hi).clamp(0.0, 1.2))
        });
    };
    // звёзды и плывущие облака
    for i in 0..30 {
        let (x, y) = ((hash(i, 1) * cols as f32) as i32, (hash(i, 2) * rows as f32 * 0.6) as i32);
        let c = g.pal(0.9);
        let on = if (g.t * 2.0 + hash(i, 3) * 9.0) as i32 % 3 == 0 { 0.6 } else { 0.22 };
        cell(g, x, y, c, on);
    }
    // захватчики шагают в такт
    if g.beat { m.n += 1; }
    let (step_x, frame) = ([0, 1, 2, 1][(m.n & 3) as usize], INVADER[(m.n & 1) as usize]);
    if rows > 24 {
        for k in 0..(cols / 16).max(1) {
            let c = g.pal(0.35 + 0.5 * (k as f32 / 4.0).fract());
            for (y, bits) in frame.iter().enumerate() {
                for x in 0..11 { if bits >> (10 - x) & 1 == 1 { cell(g, k * 16 + 2 + x + step_x, 2 + y as i32, c, 0.85); } }
            }
        }
    }
    let wide = 3;
    let n = cols / (wide + 1) + 1;
    let ground = rows - 2;
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = (g.band(u) * (ground - 2) as f32) as i32;
        for r in 0..v {
            let c = g.pal(0.15 + 0.7 * r as f32 / ground as f32);
            for x in 0..wide { cell(g, i * (wide + 1) + x, ground - 1 - r, if x == 0 { mix(c, WHITE, 0.18) } else { c }, 1.0); }
        }
        let p = (g.peak(u) * (ground - 2) as f32) as i32;
        let c = g.pal(1.0);
        for x in 0..wide { cell(g, i * (wide + 1) + x, ground - 2 - p, c, 1.0); }
    }
    let (a, b) = (g.pal(0.45), g.pal(0.12));
    for x in 0..=cols { cell(g, x, ground, a, 1.0); cell(g, x, ground + 1, if (x + (g.t * 6.0) as i32) % 4 < 2 { b } else { dim(b, 0.6) }, 1.0); }
}

pub fn capsules(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(g.fw / 17.0, 10, 48) | 1;
    let pitch = g.fw / n as f32;
    let (w, base) = (pitch * 0.30, g.fh * 0.5);
    if m.a.len() != n { m.a = vec![0.0; n]; }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(((u - 0.5).abs() * 2.0).powf(0.9) * 0.9);
        m.a[i] += (v - m.a[i]) * (1.0 - (-g.dt * if v > m.a[i] { 30.0 } else { 9.0 }).exp());
        let (x, half) = ((i as f32 + 0.5) * pitch, w + m.a[i] * g.fh * 0.40);
        let (c0, c1) = (g.pal(0.15 + u * 0.35), g.pal(0.55 + u * 0.4));
        let v = m.a[i];
        // общая трубка, внутри — светящийся столб
        g.slab(x - w * 1.35, g.fh * 0.05, x + w * 1.35, g.fh * 0.95, w * 1.35, 0.055, false, |x, _| dim(c1, 0.6 + x * x));
        g.slab(x - w * 2.3, base - half - w, x + w * 2.3, base + half + w, w * 2.3, 0.10 + v * 0.20, false, |x, y| dim(c1, (1.0 - x * x) * (1.0 - (y * 2.0 - 1.0).powi(4))));
        g.slab(x - w, base - half, x + w, base + half, w, 0.98, true, |x, y| {
            let e = (y * 2.0 - 1.0).abs();
            let c = mix(c0, c1, e);
            let k = 0.72 + v * 0.55 - x * x * 0.30;
            let gloss = step(0.35, 0.0, (x + 0.35).abs()) * (0.18 + 0.35 * e);
            [c[0] * k + gloss, c[1] * k + gloss, c[2] * k + gloss]
        });
    }
}

pub fn dot_matrix(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let s = (g.fh / 24.0 / g.dens.sqrt()).max(3.0);
    let (cols, rows) = ((g.fw / s) as usize, (g.fh / s) as usize);
    if m.a.len() != cols * rows { m.a = vec![0.0; cols * rows]; }
    let (ox, oy) = ((g.fw - cols as f32 * s) * 0.5, (g.fh - rows as f32 * s) * 0.5);
    let mid = rows as f32 * 0.5;
    for x in 0..cols {
        let u = (x as f32 + 0.5) / cols as f32;
        let v = g.band(u) * mid * 1.02;
        for y in 0..rows {
            let e = (y as f32 + 0.5 - mid).abs();
            let on = (v - e + 0.5).clamp(0.0, 1.0);
            let q = &mut m.a[y * cols + x];
            *q = (*q * (-g.dt * 9.0).exp()).max(on);
            let k = *q;
            // горящие точки крупнее, волна ряби бежит от центра
            let wave = 0.5 + 0.5 * sin(((x as f32 - cols as f32 * 0.5).hypot(y as f32 - mid)) * 0.55 - g.t * 4.0);
            let c = g.pal(0.12 + 0.86 * (e / mid * 0.75 + u * 0.25));
            let (px, py) = (ox + (x as f32 + 0.5) * s, oy + (y as f32 + 0.5) * s);
            g.disc(px, py, s * (0.13 + k * 0.27), c, 0.10 + wave * 0.10 * (0.3 + g.level) + k * 1.05);
        }
    }
}

/// Изометрия: поле столбиков с гранями, тенью и светом сверху.
pub fn iso(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.clock += g.dt * 9.0;
    if m.clock >= 1.0 || m.hist.is_empty() { m.clock = 0.0; m.hist.push_front(g.now()); m.hist.truncate(12); }
    let (nx, nz) = (g.many(13.0, 8, 22), 9usize);
    let s = (g.fw / (nx + nz) as f32 * 1.75).min(g.fh * 1.62 / (nx + nz) as f32 * 1.7);
    let (hx, hy) = (s * 0.5, s * 0.29);
    let (ox, oy) = (g.cx - (nx as f32 - nz as f32) * hx * 0.5, g.fh * 0.63 - (nx + nz) as f32 * hy * 0.5);
    let tall = g.fh * 0.40;
    let at = |x: f32, z: f32, h: f32| (ox + (x - z) * hx, oy + (x + z) * hy - h);
    for z in 0..nz {
        let row = m.hist.get(nz - 1 - z).copied().unwrap_or([0.0; 64]);
        for x in 0..nx {
            let u = (x as f32 + 0.5) / nx as f32;
            let v = if z == nz - 1 { g.band(u * 0.92) } else { G::was(&row, u * 0.92) };
            let h = v * tall * (0.45 + 0.55 * (z + 1) as f32 / nz as f32) + 1.5 * g.u;
            let (a, b) = (0.10, 0.90);
            let (x0, x1, z0, z1) = (x as f32 + a, x as f32 + b, z as f32 + a, z as f32 + b);
            let c = g.pal(0.12 + u * 0.35 + v * 0.5);
            let near = 0.55 + 0.45 * z as f32 / (nz - 1) as f32;
            let c = dim(c, near);
            let (l0, l1, r1) = (at(x0, z1, 0.0), at(x1, z1, 0.0), at(x1, z0, 0.0));
            let up = |p: (f32, f32)| (p.0, p.1 - h);
            let foot = l1.1;
            g.poly(&[l0, l1, up(l1), up(l0)], 1.0, true, |_, y| dim(c, 0.30 + 0.34 * ((foot - y) / h).clamp(0.0, 1.0)));
            g.poly(&[l1, r1, up(r1), up(l1)], 1.0, true, |_, y| dim(c, 0.14 + 0.24 * ((foot - y) / h).clamp(0.0, 1.0)));
            let top = [at(x0, z0, h), up(r1), up(l1), up(l0)];
            g.poly(&top, 1.0, true, |_, _| mix(c, WHITE, 0.12 + v * 0.28));
            g.trace(&top, true, 0.4 * g.u, |_| dim(WHITE, 0.10 + v * 0.35));
        }
    }
}

pub fn glitch(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    if g.beat { m.clock = 1.0; m.n = (g.rnd() * 9999.0) as i32; }
    m.clock = (m.clock - g.dt * 2.6).max(0.0);
    let hit = m.clock * g.punch.min(1.5);
    let n = g.many(g.fw / 8.0, 16, 90);
    let pitch = g.fw / n as f32;
    let tick = (g.t * 14.0) as i32;
    // три канала рисуются со своим сдвигом, на ударе они расходятся
    let split = (1.2 + hit * 13.0 + g.high * 5.0) * g.u;
    let base = g.pal(0.6);
    let parts = [[base[0].max(0.75), 0.05, 0.15], [0.05, base[1].max(0.75), 0.1], [0.15, 0.15, base[2].max(0.8)]];
    let bands = 18;
    let slide: Vec<f32> = (0..bands).map(|r| {
        let h = hash(r, m.n + tick / 2);
        if h > 0.55 { (hash(r, tick) - 0.5) * (hit * 0.34 + g.level * 0.02) * g.fw } else { 0.0 }
    }).collect();
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(u) * g.fh * 0.84;
        for (k, c) in parts.iter().enumerate() {
            let dx = (k as f32 - 1.0) * split;
            let cell = g.fh / bands as f32;
            for r in 0..bands as usize {
                let (y1, y0) = (g.fh - r as f32 * cell, g.fh - (r + 1) as f32 * cell);
                let top = (g.fh - v).max(y0);
                if top >= y1 { break; }
                let x = i as f32 * pitch + dx + slide[r];
                let scan = 0.72 + 0.28 * ((r + tick as usize) % 3) as f32 * 0.5;
                g.slab(x + pitch * 0.12, top, x + pitch * 0.88, y1 - 0.8 * g.u, 0.0, 0.85 * scan, false, |_, _| *c);
            }
        }
    }
    // блоки сбоя, строки и полоса шума
    for k in 0..(3.0 + hit * 22.0) as i32 {
        let (a, b, c) = (hash(k, tick), hash(k + 40, tick), hash(k + 80, tick));
        let col = g.pal(c);
        let (x, y) = (a * g.fw, b * g.fh);
        g.slab(x, y, x + (0.02 + c * 0.16) * g.fw, y + (1.0 + c * 5.0) * g.u, 0.0, 0.25 + hit * 0.6, false, |_, _| col);
    }
    let bar = (g.t * 0.27).fract() * g.fh * 1.3 - g.fh * 0.15;
    let c = g.pal(0.8);
    g.slab(0.0, bar, g.fw, bar + g.fh * 0.09, 0.0, 0.10 + hit * 0.12, false, |_, y| dim(c, y));
}

pub fn piano_roll(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let keys = ((30.0 * g.dens) as usize).clamp(18, 48);
    let (kh, kw) = (g.fh / keys as f32, (g.fw * 0.10).max(14.0));
    let speed = g.fw * 0.22;
    if m.a.len() != keys { m.a = vec![0.0; keys]; }
    // m.a — нота звучит (номер в parts + 1)
    for p in &mut m.parts { p.x += speed * g.dt; if p.own > 0.0 { p.z += speed * g.dt; p.x -= speed * g.dt; } }
    let edge = g.fw;
    m.parts.retain(|p| p.x < edge);
    let black = |k: usize| matches!(k % 12, 1 | 3 | 6 | 8 | 10);
    for k in 0..keys {
        let u = (k as f32 + 0.5) / keys as f32;
        let v = g.band(u * 0.92);
        let around = (g.band((u - 0.05) * 0.92) + g.band((u + 0.05) * 0.92)) * 0.5;
        let on = v > 0.16 && v > around * 0.94;
        let live = m.parts.iter().position(|p| p.own > 0.0 && p.vx == k as f32);
        match (on, live) {
            (true, None) => m.parts.push(Part { x: 0.0, z: 0.0, vx: k as f32, own: 1.0, tone: u, size: v, ..Default::default() }),
            (true, Some(i)) => m.parts[i].size = m.parts[i].size.max(v),
            (false, Some(i)) => if m.parts[i].z > g.fw * 0.012 { m.parts[i].own = 0.0 },
            _ => {}
        }
        m.a[k] = (m.a[k] - g.dt * 4.0).max(if on { v.max(0.4) } else { 0.0 });
        let y = g.fh - (k + 1) as f32 * kh;
        let c = g.pal(0.4);
        if black(k) { g.slab(kw, y, g.fw, y + kh, 0.0, 0.035, false, |_, _| c); }
        if k % 12 == 0 { g.line(kw, y + kh, g.fw, y + kh, 0.35 * g.u, c, 0.22); }
    }
    for i in 0..9 {
        let x = kw + ((i as f32 / 8.0 + g.t * speed / (g.fw - kw) * 1.0).fract()) * (g.fw - kw);
        let c = g.pal(0.4);
        g.line(x, 0.0, x, g.fh, 0.3 * g.u, c, 0.13);
    }
    for p in m.parts.clone() {
        let y = g.fh - (p.vx + 1.0) * kh;
        let c = g.pal(0.15 + p.tone * 0.85);
        let k = (0.45 + p.size * 0.75) * if p.own > 0.0 { 1.25 } else { 0.85 };
        g.slab(kw + p.x, y + kh * 0.12, kw + p.x + p.z.max(2.0), y + kh * 0.88, kh * 0.3, 0.95, true, |_, y| dim(c, k * (0.72 + 0.4 * y)));
        if p.own > 0.0 { g.glow(kw, y + kh * 0.5, kh * 2.6, c, 0.35 + p.size * 0.6); }
    }
    for k in 0..keys {
        let y = g.fh - (k + 1) as f32 * kh;
        let (v, c) = (m.a[k], g.pal(0.15 + 0.85 * k as f32 / keys as f32));
        let (tone, w) = if black(k) { ([0.05; 3], kw * 0.64) } else { ([0.82; 3], kw) };
        g.slab(0.0, y, kw, y + kh - 0.6, 0.0, 1.0, true, |x, _| dim([0.78; 3], 0.75 - 0.15 * x));
        g.slab(0.0, y + 0.3, w - g.u, y + kh - 0.6, kh * 0.18, 1.0, true, |x, y| {
            let base = dim(tone, 0.70 + 0.18 * y - 0.10 * x);
            mix(base, c, (v * 1.5).min(0.95))
        });
    }
}
