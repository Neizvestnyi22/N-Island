//! Сцены с предметами: приборы, лампы, город, гроза, медуза.

use super::crew;
use super::pen::*;
use super::{Mem, Part};
use std::f32::consts::{PI, TAU};

fn inks(g: &G, a: f32, b: f32) -> Vec<C> { (0..=64).map(|i| g.pal(a + (b - a) * i as f32 / 64.0)).collect() }
#[inline(always)]
fn ink(l: &[C], t: f32) -> C { l[(t.clamp(0.0, 1.0) * 64.0) as usize] }

/// Два стрелочных прибора с подсветкой шкалы.
pub fn vu(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    if m.a.len() != 4 { m.a = vec![0.0; 4]; }
    let want = [(g.group(0.0, 0.45) * 1.25).min(1.05), (g.group(0.25, 0.95) * 1.7).min(1.05)];
    let paper = if g.own { hex(0xFFDFA0) } else { mix(g.pal(0.85), WHITE, 0.45) };
    let (hot, ink_c) = (if g.own { hex(0xE8391E) } else { g.pal(0.98) }, [0.10, 0.07, 0.05]);
    let stack = g.fw < g.fh * 1.35;
    for k in 0..2 {
        // стрелка с инерцией: разгоняется, проскакивает и возвращается
        let (p, v) = (m.a[k], m.a[k + 2]);
        let acc = (want[k] - p) * 190.0 - v * 17.0;
        m.a[k + 2] = v + acc * g.dt.min(0.03);
        m.a[k] = (p + m.a[k + 2] * g.dt.min(0.03)).clamp(-0.02, 1.08);
        let (w, h) = if stack { (g.fw * 0.92, g.fh * 0.46) } else { (g.fw * 0.47, g.fh * 0.92) };
        let h = h.min(w * 0.72);
        let (x0, y0) = if stack { (g.cx - w * 0.5, g.cy + (k as f32 - 1.0) * (h + 4.0 * g.u) + 2.0 * g.u) } else { (g.cx + (k as f32 - 1.0) * (w + 6.0 * g.u) + 3.0 * g.u, g.cy - h * 0.5) };
        let (x1, y1) = (x0 + w, y0 + h);
        let r = 7.0 * g.u;
        g.slab(x0, y0, x1, y1, r, 1.0, true, |x, y| dim([0.085, 0.08, 0.085], 0.6 + y * 0.9 - x * x * 0.1));
        g.slab(x0 + 1.0, y0 + 1.0, x1 - 1.0, y0 + 2.0 * g.u, r, 0.35, false, |x, _| dim(WHITE, 0.5 - 0.4 * x * x));
        let pad = 5.0 * g.u;
        let (a0, b0, a1, b1) = (x0 + pad, y0 + pad, x1 - pad, y1 - h * 0.17);
        let lamp = 0.62 + g.level * 0.28 + g.kick * 0.06;
        g.slab(a0, b0, a1, b1, 4.0 * g.u, 1.0, true, |x, y| {
            // лампочка снизу за шкалой
            let d = (x * x * 0.55 + (y - 0.05).powi(2) * 0.9).sqrt();
            dim(paper, lamp * (1.05 - d * 0.62) * (0.985 + 0.015 * sin(y * 300.0)))
        });
        let (ox, oy) = ((a0 + a1) * 0.5, b1 + h * 0.20);
        let rad = (oy - b0) * 0.80;
        let ang = |t: f32| -PI * 0.5 + (t - 0.5) * 1.55;
        let at = |t: f32, r: f32| (ox + ang(t).cos() * r, oy + ang(t).sin() * r);
        let arc: Vec<(f32, f32)> = (0..=60).map(|i| at(i as f32 / 60.0, rad)).collect();
        for w in 0..60 {
            let red = w >= 44;
            g.stick(arc[w].0, arc[w].1, arc[w + 1].0, arc[w + 1].1, if red { 1.7 } else { 0.8 } * g.u, if red { hot } else { ink_c }, 0.95);
        }
        for i in 0..=40 {
            let t = i as f32 / 40.0;
            let (p, q) = (at(t, rad), at(t, rad + if i % 5 == 0 { 7.0 } else { 3.6 } * g.u));
            g.stick(p.0, p.1, q.0, q.1, if i % 5 == 0 { 0.75 } else { 0.45 } * g.u, if t > 0.73 { hot } else { ink_c }, 0.95);
        }
        letters(g, ox - 8.5 * g.u, b0 + (b1 - b0) * 0.60, 9.0 * g.u, ink_c);
        let (n, s) = (at(m.a[k], rad + 6.0 * g.u), at(m.a[k], rad * 0.36));
        let off = 2.4 * g.u;
        g.stick(s.0 + off, s.1 + off, n.0 + off, n.1 + off, 0.8 * g.u, ink_c, 0.20);
        g.stick(s.0, s.1, n.0, n.1, 0.75 * g.u, [0.12, 0.04, 0.03], 1.0);
        // стекло
        g.slab(a0, b0, a1, b1, 4.0 * g.u, 1.0, false, |x, y| dim(WHITE, step(0.25, 0.0, (x + y * 0.55 - 0.05).abs()) * 0.10 * y));
        // цоколь и лампочка перегруза
        g.slab(a0, b1, a1, y1 - 3.0 * g.u, 2.0 * g.u, 1.0, true, |x, y| dim([0.12, 0.115, 0.12], 0.7 + y * 0.7 - x * x * 0.15));
        g.round(ox, (b1 + y1) * 0.5 - 1.0 * g.u, h * 0.055, 1.0, |d| dim([0.55; 3], 1.0 - d * 0.75), true);
        let over = (m.a[k] - 0.73).max(0.0) * 3.4;
        g.disc(a1 - 6.0 * g.u, (b1 + y1) * 0.5 - 1.0 * g.u, 2.0 * g.u, hot, 0.22 + over * 1.6);
        g.glow(a1 - 6.0 * g.u, (b1 + y1) * 0.5 - 1.0 * g.u, 9.0 * g.u, hot, over * 0.8);
        for i in 0..8 {
            let on = m.a[k] * 8.0 > i as f32;
            let c = if i > 5 { hot } else if g.own { hex(0x5CE06A) } else { g.pal(0.6) };
            g.disc(a0 + (5.0 + i as f32 * 5.4) * g.u, (b1 + y1) * 0.5 - 1.0 * g.u, 1.5 * g.u, c, if on { 1.0 } else { 0.12 });
        }
    }
}

/// Буквы «VU» штрихами.
fn letters(g: &mut G, x: f32, y: f32, s: f32, c: C) {
    let r = 0.85 * g.u;
    g.stick(x, y, x + s * 0.4, y + s, r, c, 0.9);
    g.stick(x + s * 0.4, y + s, x + s * 0.8, y, r, c, 0.9);
    let u: Vec<(f32, f32)> = (0..=12).map(|i| { let a = PI - i as f32 / 12.0 * PI; (x + s * 1.45 + a.cos() * s * 0.33, y + s * 0.66 + a.sin() * s * 0.34) }).collect();
    g.stick(x + s * 1.12, y, u[0].0, u[0].1, r, c, 0.9);
    for w in u.windows(2) { g.stick(w[0].0, w[0].1, w[1].0, w[1].1, r, c, 0.9); }
    g.stick(x + s * 1.78, y, u[12].0, u[12].1, r, c, 0.9);
}

/// Четыре прожектора с рифлёными линзами и лучами на стене.
pub fn lamps(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    if m.a.len() != 4 { m.a = vec![0.0; 4]; }
    let parts = [g.group(0.0, 0.10) * 1.15, g.group(0.12, 0.36) * 1.3, g.group(0.36, 0.62) * 1.6, g.group(0.62, 1.0) * 2.0];
    let own = [0xFF2D1E, 0xFFB800, 0x28D04A, 0x2C78FF];
    let r = (g.fw * 0.090).min(g.fh * 0.27);
    let y = g.fh * 0.66;
    for i in 0..4 {
        let v = (parts[i] * parts[i] * 1.5).min(1.25);
        // нить накала греется быстро, остывает медленно
        m.a[i] += (v - m.a[i]) * (1.0 - (-g.dt * if v > m.a[i] { 32.0 } else { 7.5 }).exp());
        let k = m.a[i];
        let c = if g.own { hex(own[i]) } else { g.pal(0.08 + i as f32 * 0.30) };
        let x = g.fw * (0.14 + i as f32 * 0.24);
        // луч вверх и пятно на стене
        let (top, wide) = (g.fh * 0.02, r * 2.1);
        for yy in top as usize..y as usize {
            let f = (y - yy as f32) / (y - top);
            let half = r * 0.75 + (wide - r * 0.75) * f;
            for xx in (x - half).max(0.0) as usize..((x + half).max(0.0) as usize).min(g.w) {
                let q = ((xx as f32 + 0.5 - x) / half).abs();
                let haze = 0.72 + 0.5 * noise(xx as f32 * 0.02 / g.u + i as f32 * 7.0, yy as f32 * 0.03 / g.u - g.t * 0.5);
                g.lit(yy * g.w + xx, c, (1.0 - q * q).powi(2) * (1.0 - f * 0.72) * k * 0.30 * haze);
            }
        }
        g.glow(x, top + g.fh * 0.05, wide * 1.25, c, k * 0.30);
        g.round(x, y, r * 1.20, 1.0, |d| dim([0.20, 0.20, 0.22], 0.35 + step(0.80, 0.98, d) * 0.9 - d * 0.1), true);
        for b in 0..8 { let a = b as f32 / 8.0 * TAU + 0.39; g.round(x + a.cos() * r * 1.10, y + a.sin() * r * 1.10, r * 0.045, 1.0, |d| dim([0.75; 3], 1.0 - d * 0.8), true); }
        g.round(x, y, r, 1.0, |d| {
            // кольца линзы Френеля
            let ribs = 0.80 + 0.20 * sin(d * d * 46.0);
            let heat = (1.0 - d * d).powi(2);
            let l = 0.075 + k * (0.42 + heat * 0.85) * ribs;
            let w = heat.powi(3) * k * 0.85;
            [c[0] * l + w, c[1] * l + w, c[2] * l + w]
        }, true);
        g.glow(x, y, r * 2.5, c, k * 0.42);
        g.glow(x - r * 0.38, y - r * 0.45, r * 0.30, WHITE, 0.28);
        let e: Vec<(f32, f32)> = (0..=16).map(|j| { let a = PI * 0.15 + j as f32 / 16.0 * PI * 0.7; (x + a.cos() * r * 0.86, y + a.sin() * r * 0.86) }).collect();
        g.trace(&e, false, 0.8 * g.u, |t| dim(WHITE, 0.16 * sin(t * PI)));
        // отсвет на полу
        g.slab(x - r * 1.5, g.fh * 0.965, x + r * 1.5, g.fh, 0.0, 0.10 + k * 0.5, false, |q, _| dim(c, (1.0 - q * q).powi(2)));
    }
}

/// Маленькие знаки 5×7 для «матрицы».
const SIGNS: [[u8; 7]; 20] = [
    [14, 1, 1, 14, 16, 16, 31], [31, 1, 2, 4, 4, 8, 8], [4, 31, 5, 5, 9, 9, 18], [31, 1, 6, 4, 8, 16, 0], [2, 4, 12, 20, 4, 4, 4],
    [4, 31, 17, 1, 2, 4, 8], [0, 31, 4, 4, 4, 31, 0], [2, 31, 6, 10, 18, 2, 6], [8, 31, 9, 9, 17, 2, 4], [31, 0, 31, 1, 2, 4, 8],
    [10, 31, 10, 2, 4, 8, 0], [16, 17, 9, 1, 2, 4, 24], [31, 4, 4, 31, 4, 8, 16], [14, 0, 31, 4, 4, 8, 16], [8, 8, 12, 10, 8, 8, 8],
    [31, 1, 10, 4, 10, 16, 0], [4, 31, 2, 4, 14, 21, 4], [14, 17, 19, 21, 25, 17, 14], [4, 12, 4, 4, 4, 4, 14], [31, 2, 4, 2, 1, 17, 14],
];

pub fn matrix(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let layers = 2;
    for layer in 0..layers {
        let near = layer as f32;
        let px = ((g.m / 165.0) * (0.8 + near * 0.55) / g.dens.sqrt()).max(0.8);
        let (cw, ch) = (px * 6.4, px * 8.6);
        let (cols, rows) = ((g.fw / cw) as i32 + 1, (g.fh / ch) as i32 + 2);
        for c in 0..cols {
            let u = (c as f32 + 0.5) / cols as f32;
            let v = g.band(u * 0.92);
            for s in 0..2 {
                let h = hash(c * 3 + s, 5 + layer * 9);
                let key = (layer * 4096 + c * 2 + s) as usize;
                if m.a.len() <= key { m.a.resize(key + 1, -1.0); }
                let long = 7.0 + h * 13.0;
                if m.a[key] < 0.0 { m.a[key] = h * (rows as f32 + long) + 0.001; }
                m.a[key] += g.dt * (3.5 + h * 5.0 + v * 34.0) * (0.7 + near * 0.5);
                if m.a[key] > rows as f32 + long { m.a[key] = 0.0; }
                let head = m.a[key];
                for k in 0..long as i32 {
                    let r = head as i32 - k;
                    if r < 0 || r >= rows { continue; }
                    let fade = 1.0 - k as f32 / long;
                    // знаки меняются на ходу, у головы чаще
                    let tick = (g.t * if k < 2 { 11.0 } else { 1.3 } + hash(c, r) * 9.0) as i32;
                    let sign = &SIGNS[(hash(c + tick * 7, r + layer * 31) * 19.99) as usize];
                    let col = if k == 0 { mix(g.pal(1.0), WHITE, 0.6) } else { g.pal(0.25 + fade * 0.55) };
                    let a = if k == 0 { 1.15 } else { fade.powf(1.3) * (0.30 + v * 0.95) } * (0.38 + near * 0.62);
                    glyph(g, c as f32 * cw, r as f32 * ch, px, sign, col, a);
                    if k == 0 { g.glow(c as f32 * cw + px * 2.5, r as f32 * ch + px * 3.5, px * 9.0, col, 0.16 + v * 0.3); }
                }
            }
        }
    }
}
fn glyph(g: &mut G, x: f32, y: f32, px: f32, sign: &[u8; 7], c: C, a: f32) {
    for (j, row) in sign.iter().enumerate() {
        let mut i = 0;
        while i < 5 {
            if row >> (4 - i) & 1 == 0 { i += 1; continue; }
            let from = i;
            while i < 5 && row >> (4 - i) & 1 == 1 { i += 1; }
            g.slab(x + from as f32 * px, y + j as f32 * px, x + i as f32 * px - px * 0.12, y + (j as f32 + 0.86) * px, 0.0, a, false, |_, _| c);
        }
    }
}

pub fn synthwave(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let own = g.own;
    let pick = |g: &G, real: u32, t: f32| if own { mix(hex(real), g.pal(t), 0.35) } else { g.pal(t) };
    let (night, dusk, pink, cyan, gold) = (pick(g, 0x12043A, 0.03), pick(g, 0x7A1A78, 0.35), pick(g, 0xFF3FA4, 0.55), pick(g, 0x3FE8FF, 0.98), pick(g, 0xFFC24A, 0.9));
    let line = g.fh * 0.60;
    for y in 0..line as usize {
        let f = y as f32 / line;
        let c = mix(dim(night, 0.55), dim(dusk, 0.55 + g.level * 1.1 + g.kick * 0.15), f * f);
        g.wash(y, c);
    }
    for i in 0..110 {
        let y = hash(i, 52) * line * 0.75;
        let k = (0.25 + 0.75 * hash(i, 53)) * (0.5 + 0.5 * sin(g.t * (1.0 + hash(i, 54) * 3.0) + i as f32)) * (1.0 - y / line);
        g.disc(hash(i, 51) * g.fw, y, (0.4 + hash(i, 55).powi(6)) * g.u, WHITE, k * (0.55 + g.high));
    }
    // солнце с прорезями
    let (sy, r) = (line - g.m * 0.20, g.m * (0.255 + g.bass * 0.020));
    g.glow(g.cx, sy, r * 2.3, pink, 0.30 + g.bass * 0.40);
    let shine = 0.72 + g.level * 0.45 + g.kick * 0.18;
    let (x0, x1) = ((g.cx - r - 1.0).max(0.0) as usize, ((g.cx + r + 2.0) as usize).min(g.w));
    for y in (sy - r - 1.0).max(0.0) as usize..(line as usize).min((sy + r) as usize + 1) {
        let f = (y as f32 - sy + r) / (2.0 * r);
        let c = mix(gold, pink, (f * 1.25).min(1.0));
        let cut = ((f * 13.0 - g.t * 0.25).rem_euclid(1.0) - (f - 0.42).max(0.0) * 1.0 > 0.0) || f < 0.42;
        if !cut { continue; }
        for x in x0..x1 {
            let v = r + 0.5 - (x as f32 + 0.5 - g.cx).hypot(y as f32 + 0.5 - sy);
            if v > 0.0 { g.put(y * g.w + x, dim(c, shine), v.min(1.0)); }
        }
    }
    // горы: два ряда, гребень светится спектром
    for layer in 0..2 {
        let f = layer as f32;
        let top: Vec<f32> = (0..g.w).map(|x| {
            let u = x as f32 / g.fw * 2.0 - 1.0;
            let e = u.abs();
            let v = g.band(((1.0 - e) * 0.2 + e * 0.75).min(0.9));
            let rock = noise(u * (5.0 + f * 2.0) + 20.0 + f * 9.0, 2.0) * 0.6 + noise(u * 15.0 + 40.0, f) * 0.25;
            line - (rock * 0.12 + v * (0.20 - f * 0.05)) * g.fh * step(0.08 + f * 0.10, 0.62, e) - 0.5
        }).collect();
        let c = mix(dim(night, 0.35), dim(dusk, 0.45), 0.5 - f * 0.4);
        let soft = 12.0 * g.u;
        g.under(&top, line, true, |_, d| (mix(dim(dusk, 0.55), c, (d / soft).min(1.0)), 1.0));
        let pts: Vec<(f32, f32)> = (0..=g.w / 3).map(|i| { let x = (i * 3).min(g.w - 1); (x as f32, top[x]) }).collect();
        let ed = if layer == 0 { pink } else { cyan };
        let k = 0.55 + g.level * 0.5;
        g.trace(&pts, false, 0.6 * g.u, |_| dim(ed, k));
    }
    // пол уходит к горизонту
    let from = line as usize;
    let floor = g.fh - line;
    for y in from..g.h {
        let f = (y as f32 - line) / floor;
        let c = mix(dim(dusk, 0.42), dim(night, 0.30), f.sqrt());
        g.wash(y, c);
    }
    m.clock = (m.clock + g.dt * (0.35 + g.level * 1.5 + g.kick * 0.5)).rem_euclid(1.0);
    for i in 0..22 {
        let z = (i as f32 + 1.0 - m.clock) * 0.24 + 0.22;
        let y = line + floor * 0.24 / z;
        if y >= g.fh { continue; }
        let near = (1.0 - i as f32 / 22.0).powf(1.5);
        g.line(0.0, y, g.fw, y, (0.35 + near * 0.9) * g.u, pink, (0.18 + near * 0.65) * (0.45 + g.level * 0.7 + g.bass * 0.35));
    }
    for i in -26i32..=26 {
        let x = i as f32 * g.fw * 0.016;
        g.line2(g.cx + x, line, g.cx + x * 11.0, g.fh, 0.45 * g.u, dim(pink, 0.35), pink, 0.60);
    }
    // дорожка солнца на полу
    for k in 0..16 {
        let f = (k as f32 + (g.t * 1.3).fract()) / 16.0;
        let w = r * (0.75 + 0.35 * sin(k as f32 * 2.4 + g.t)) * (1.0 - f * 0.3);
        g.slab(g.cx - w, line + f * floor * 0.8, g.cx + w, line + f * floor * 0.8 + 1.2 * g.u, 0.6 * g.u, 0.28 * (1.0 - f), false, |x, _| dim(gold, 1.0 - x * x));
    }
    g.slab(0.0, line - g.u, g.fw, line + g.u, 0.0, 0.8, false, |x, y| dim(pink, (1.0 - x * x * 0.5) * (1.0 - (y * 2.0 - 1.0).abs())));
    if g.beat && g.rnd() > 0.4 { let (x, y) = (g.rnd() * g.fw, g.rnd() * line * 0.4); m.parts.push(Part { x, y, life: 0.7, full: 0.7, ..Default::default() }); }
    for p in &mut m.parts { p.life -= g.dt; p.x -= g.fw * 0.45 * g.dt; p.y += g.fh * 0.22 * g.dt; }
    m.parts.retain(|p| p.life > 0.0);
    for p in m.parts.clone() { g.line2(p.x, p.y, p.x + g.fw * 0.09, p.y - g.fh * 0.044, 0.7 * g.u, WHITE, BLACK, p.life / p.full); }
}

/// Поверхность воды сверху: круги меняют наклон, наклон ловит свет.
pub fn ripples(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let (w, h) = ((g.w / 2).max(16), (g.h / 2).max(12));
    if m.a.len() != w * h { m.a = vec![0.0; w * h]; m.b = vec![0.0; w * h]; m.clock = 0.0; }
    let drop = |a: &mut [f32], x: f32, y: f32, r: f32, k: f32| {
        for j in (y - r).max(1.0) as usize..((y + r + 1.0) as usize).min(h - 1) {
            for i in (x - r).max(1.0) as usize..((x + r + 1.0) as usize).min(w - 1) {
                let d = (i as f32 - x).hypot(j as f32 - y) / r;
                if d < 1.0 { a[j * w + i] += (1.0 + cos(d * PI)) * 0.5 * k; }
            }
        }
    };
    if g.beat { let (x, y) = (g.rnd() * w as f32, g.rnd() * h as f32); drop(&mut m.a, x, y, h as f32 * 0.075, 2.6 * g.punch.min(1.4) * (0.6 + g.bass)); }
    m.clock += g.dt * (1.5 + g.level * 14.0);
    while m.clock >= 1.0 {
        m.clock -= 1.0;
        let u = g.rnd();
        let v = g.band(u * 0.9);
        let y = g.rnd();
        if v > 0.12 { drop(&mut m.a, u * w as f32, y * h as f32, (2.0 + (1.0 - u) * 4.0) * (h as f32 / 90.0).max(0.7), v * 1.3); }
    }
    // настоящее волновое уравнение, два шага на кадр
    for _ in 0..2 {
        let a = &m.a;
        crew::rows(&mut m.b, w, |j, row| {
            if j == 0 || j == h - 1 { return; }
            let (up, own, down) = (&a[(j - 1) * w..][..w], &a[j * w..][..w], &a[(j + 1) * w..][..w]);
            for i in 1..w - 1 { row[i] = ((own[i - 1] + own[i + 1] + up[i] + down[i]) * 0.5 - row[i]) * 0.984; }
        });
        std::mem::swap(&mut m.a, &mut m.b);
    }
    let l = inks(g, 0.02, 1.0);
    let a = &m.a;
    g.rows(|g, y, line| {
        let j = (y / 2).clamp(1, h - 2);
        let v = y as f32 / g.fh;
        let slope = |q: usize| (a[q + 1] - a[q - 1], a[q + w] - a[q - w]);
        let fy = (y & 1) as f32 * 0.5;
        let last = w * h - w - 2;
        for (x, p) in line.iter_mut().enumerate() {
            let q = j * w + (x / 2).clamp(1, w - 2);
            let fx = (x & 1) as f32 * 0.5;
            let (a, b, c) = (slope(q), slope((q + 1).min(last)), slope((q + w).min(last)));
            let (nx, ny) = (a.0 + (b.0 - a.0) * fx + (c.0 - a.0) * fy, a.1 + (b.1 - a.1) * fx + (c.1 - a.1) * fy);
            let u = x as f32 / g.fw;
            // дно с солнечной сеткой преломляется волной
            let net = 1.0 - (noise(u * 9.0 + nx * 1.6 + g.t * 0.10, v * 6.0 + ny * 1.6 - g.t * 0.08) * 2.0 - 1.0).abs();
            let deep = noise(u * 2.2 - g.t * 0.05, v * 2.0 + nx * 0.8 + 11.0);
            let slope = (nx * 0.65 + ny * 0.75) * 0.9;
            let shine = (slope - 0.10).max(0.0);
            let shine = (shine * shine * 3.0).min(1.5) * 0.55;
            let c = ink(&l, 0.10 + v * 0.18 + (slope * 0.55 + 0.12).clamp(0.0, 0.75));
            let k = 0.17 + deep * 0.16 + g.level * 0.10 + (slope * 0.75).clamp(-0.12, 0.85) + net * net * net * (0.05 + g.level * 0.14);
            for n in 0..3 { p[n] += c[n] * k + shine; }
        }
    });
}

pub fn lightning(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let l = inks(g, 0.05, 1.0);
    m.turn += g.dt * (0.10 + g.mid * 0.15);
    m.clock = (m.clock - g.dt * 3.0).max(0.0);
    let flash = m.clock * (0.65 + 0.35 * sin(g.t * 70.0));
    // тучи: шум, подсвеченный изнутри
    let ceil = g.fh * 0.46;
    let (gw, gh) = (g.w / 3 + 2, (ceil / 3.0) as usize + 2);
    let map: Vec<f32> = (0..gw * gh).map(|i| {
        let (x, y) = ((i % gw) as f32 * 3.0 / g.m, (i / gw) as f32 * 3.0 / g.m);
        cloud(x * 2.4 + m.turn, y * 4.4 + noise(x * 3.0 - m.turn, 5.0) * 0.8)
    }).collect();
    let from = m.b.first().copied().unwrap_or(0.5);
    g.rows(|g, y, line| {
        let f = y as f32 / ceil;
        if f >= 1.0 { return; }
        let fy = y as f32 / 3.0;
        let j = fy as usize;
        let v = fy - j as f32;
        let (up, down) = (&map[j * gw..][..gw], &map[(j + 1) * gw..][..gw]);
        for (x, p) in line.iter_mut().enumerate() {
            let fx = x as f32 / 3.0;
            let (i, u) = (fx as usize, fx.fract());
            let c = (up[i] * (1.0 - u) + up[i + 1] * u) * (1.0 - v) + (down[i] * (1.0 - u) + down[i + 1] * u) * v;
            let thick = step(0.30 + f * 0.42, 0.62 + f * 0.36, c + 0.12);
            if thick <= 0.0 { continue; }
            let near = 1.0 - ((x as f32 / g.fw - from).abs() * 1.9).min(1.0);
            let k = thick * (0.06 + c * 0.10 + g.bass * 0.16 * c + flash * (0.20 + near * near * 0.95) * c);
            let c = ink(&l, 0.20 + c * 0.45 + flash * 0.2);
            for n in 0..3 { p[n] += c[n] * k; }
        }
    });
    if g.beat || (g.high > 0.5 && m.parts.is_empty() && g.rnd() > 0.96) {
        m.clock = 1.0;
        let x = 0.12 + g.rnd() * 0.76;
        m.b = vec![x];
        for _ in 0..if g.punch > 1.2 { 2 } else { 1 } {
            // главный разряд ломается всё мельче, ветви слабее
            let start = (x * g.fw, g.fh * 0.16);
            let to = (start.0 + g.any() * g.fw * 0.22, g.fh * 0.93);
            let id = m.n + 1;
            m.n = id;
            bolt(g, &mut m.more, start, to, 1.0, 0, id);
            m.parts.push(Part { x: to.0, y: to.1, own: id as f32, life: 0.55, full: 0.55, ..Default::default() });
        }
    }
    for p in &mut m.parts { p.life -= g.dt; }
    m.parts.retain(|p| p.life > 0.0);
    let alive: Vec<(i32, f32)> = m.parts.iter().map(|p| (p.own as i32, p.life / p.full)).collect();
    m.more.retain(|s| alive.iter().any(|a| a.0 == s.own as i32));
    for s in &m.more {
        let k = alive.iter().find(|a| a.0 == s.own as i32).map_or(0.0, |a| a.1);
        let blink = if k > 0.55 { 1.0 } else { k * 1.6 * (0.55 + 0.45 * sin(g.t * 95.0)) };
        let c = ink(&l, 0.75);
        g.line(s.x, s.y, s.vx, s.vy, s.size * 5.5 * g.u, c, 0.05 * blink * s.size);
        g.line(s.x, s.y, s.vx, s.vy, (0.35 + s.size * 1.25) * g.u, mix(c, WHITE, 0.45 + s.size * 0.4), blink * (0.45 + s.size * 0.75));
    }
    // земля, дождь и вспышка в точке удара
    let c = ink(&l, 0.6);
    let ground = g.fh * 0.93;
    g.slab(0.0, ground, g.fw, g.fh, 0.0, 1.0, true, |_, y| dim(c, 0.03 + y * 0.05 + flash * 0.18 * y));
    for p in m.parts.clone() { let k = p.life / p.full; g.glow(p.x, ground, g.m * 0.22, c, k * 0.75); g.glow(p.x, ground, g.m * 0.05, WHITE, k * 1.2); }
    for i in 0..(80.0 * g.dens) as i32 {
        let h = hash(i, 61);
        let y = (hash(i, 62) + g.t * (1.3 + h * 0.8)).fract() * g.fh * 0.95;
        let x = hash(i, 63 + (g.t * (1.3 + h * 0.8) + hash(i, 62)) as i32) * g.fw - y * 0.10;
        g.line(x, y, x - 1.6 * g.u, y + 13.0 * g.u, 0.28 * g.u, c, 0.05 + g.level * 0.15 + flash * 0.25);
    }
}
fn bolt(g: &mut G, out: &mut Vec<Part>, a: (f32, f32), b: (f32, f32), size: f32, depth: i32, id: i32) {
    let mut pts = vec![a, b];
    let mut shake = (b.0 - a.0).hypot(b.1 - a.1) * 0.13;
    for _ in 0..6 {
        let mut next = Vec::with_capacity(pts.len() * 2);
        for w in pts.windows(2) {
            let (dx, dy) = (w[1].0 - w[0].0, w[1].1 - w[0].1);
            let (k, len) = (g.any() * shake, dx.hypot(dy).max(1.0));
            next.push(w[0]);
            next.push(((w[0].0 + w[1].0) * 0.5 - dy / len * k, (w[0].1 + w[1].1) * 0.5 + dx / len * k));
        }
        next.push(b);
        pts = next;
        shake *= 0.52;
    }
    for (i, w) in pts.windows(2).enumerate() {
        let f = i as f32 / pts.len() as f32;
        out.push(Part { x: w[0].0, y: w[0].1, vx: w[1].0, vy: w[1].1, size: size * (1.0 - f * if depth > 0 { 0.85 } else { 0.35 }), own: id as f32, ..Default::default() });
        if depth < 3 && i % 5 == 2 && g.rnd() > 0.52 + depth as f32 * 0.12 {
            let (dx, dy) = (b.0 - w[0].0, b.1 - w[0].1);
            let (turn, k) = (g.any() * 0.95, 0.22 + g.rnd() * 0.30);
            bolt(g, out, w[0], (w[0].0 + (dx * turn.cos() - dy * turn.sin()) * k, w[0].1 + (dx * turn.sin() + dy * turn.cos()) * k), size * 0.48, depth + 1, id);
        }
    }
}

/// Лазеры в дыму и зеркальный шар.
pub fn laser(g: &mut G, m: &mut Mem) {
    g.fade(0.25);
    m.turn += g.dt * (0.45 + g.mid * 1.6);
    if g.beat { m.n += 1; m.clock = 1.0; }
    m.clock = (m.clock - g.dt * 3.5).max(0.0);
    let l = inks(g, 0.05, 1.0);
    let (floor, n) = (g.fh * 0.98, 7);
    for s in 0..4 {
        let x = g.fw * [0.03, 0.97, 0.33, 0.67][s];
        let dir = [1.0f32, -1.0, 0.45, -0.45][s];
        let v = g.group(s as f32 * 0.18, s as f32 * 0.18 + 0.2);
        for k in 0..n {
            let f = (k as f32 + 0.5) / n as f32 - 0.5;
            let sway = match m.n % 4 { 0 => sin(m.turn + k as f32 * 0.35), 1 => sin(m.turn * 1.4) * f * 2.4, 2 => (sin(m.turn * 0.8 + s as f32) * 1.2).clamp(-1.0, 1.0), _ => sin(m.turn * 2.0 + s as f32 * 1.5) * 0.7 };
            let a = -PI * 0.5 + dir * 0.42 + sway * 0.34 + f * (0.35 + g.bass * 0.75);
            let long = g.fw.hypot(g.fh);
            let (dx, dy) = (a.cos(), a.sin());
            let c = ink(&l, 0.12 + s as f32 * 0.24 + f * 0.25);
            let on = 0.18 + v * 0.95 + m.clock * 0.45;
            // дым: яркость луча неровная
            let pts: Vec<(f32, f32)> = (0..=24).map(|i| { let q = i as f32 / 24.0 * long; (x + dx * q, floor + dy * q) }).collect();
            let smoke: Vec<f32> = pts.iter().map(|p| 0.35 + 1.1 * noise(p.0 * 0.016 / g.u + g.t * 0.35, p.1 * 0.016 / g.u - g.t * 0.15)).collect();
            let fog = |t: f32| { let q = t * 23.99; let i = q as usize; (smoke[i] + (smoke[i + 1] - smoke[i]) * (q - i as f32)) * (1.0 - t * 0.75) };
            g.trace(&pts, false, 3.4 * g.u, |t| dim(c, on * 0.085 * fog(t)));
            g.trace(&pts, false, 0.55 * g.u, |t| dim(mix(c, WHITE, 0.35), on * fog(t)));
        }
        g.star(x, floor, 2.6 * g.u, ink(&l, 0.12 + s as f32 * 0.24), 0.8 + v * 0.6);
    }
    // зеркальный шар
    let (bx, by, r) = (g.cx, g.m * 0.155, g.m * 0.088);
    g.stick(bx, 0.0, bx, by - r, 0.5 * g.u, [0.35; 3], 0.9);
    let c = ink(&l, 0.6);
    g.glow(bx, by, r * 3.2, c, 0.12 + g.bass * 0.35);
    for y in (by - r).max(0.0) as usize..((by + r) as usize + 1).min(g.h) {
        for x in (bx - r).max(0.0) as usize..((bx + r) as usize + 1).min(g.w) {
            let (dx, dy) = ((x as f32 + 0.5 - bx) / r, (y as f32 + 0.5 - by) / r);
            let d = dx * dx + dy * dy;
            if d >= 1.0 { continue; }
            let lat = dy.asin() / PI * 13.0;
            let lon = (dx / (1.0 - dy * dy).sqrt()).clamp(-1.0, 1.0).asin() / PI * 17.0 * (1.0 - dy * dy).sqrt().max(0.3) + m.turn * 1.4;
            let (i, j) = (lon.floor(), lat.floor());
            let (u, v) = (lon - i, lat - j);
            let gap = step(0.0, 0.12, u.min(1.0 - u).min(v.min(1.0 - v)));
            let h = hash(i as i32, j as i32 + 50);
            let spark = (h + g.t * (0.7 + h)).fract().powi(9);
            let k = (0.10 + h * 0.32 + spark * 1.3) * gap * (1.0 - d * 0.55);
            let col = mix(ink(&l, h), WHITE, 0.35);
            let q = ((r * (1.0 - d.sqrt())) + 0.3).min(1.0);
            g.put(y * g.w + x, dim(col, k), q);
        }
    }
    // зайчики по залу
    for i in 0..(46.0 * g.dens) as i32 {
        let (a, q) = (hash(i, 71) * TAU + m.turn * 0.35, 0.22 + hash(i, 72) * 1.1);
        let (x, y) = (bx + a.cos() * q * g.fw * 0.6, by + (a.sin() * 0.5 + 0.45) * q * g.fh);
        let v = g.band(hash(i, 73) * 0.9);
        g.slab(x - 2.2 * g.u, y - 1.3 * g.u, x + 2.2 * g.u, y + 1.3 * g.u, g.u, 0.05 + v * 0.55, false, |_, _| ink(&l, hash(i, 74)));
    }
}

/// Ночной город у воды: окна — спектр, внизу отражение.
pub fn city(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let l = inks(g, 0.02, 1.0);
    let water = g.fh * 0.76;
    for y in 0..water as usize {
        let f = y as f32 / water;
        let c = mix(dim(ink(&l, 0.05), 0.10), dim(ink(&l, 0.45), 0.20 + g.level * 0.16), f.powi(3));
        g.wash(y, c);
    }
    for i in 0..80 { let y = hash(i, 82) * water * 0.6; g.disc(hash(i, 81) * g.fw, y, 0.42 * g.u, WHITE, (0.10 + 0.4 * hash(i, 83)) * (0.5 + 0.5 * sin(g.t * 2.0 + i as f32)) * (0.5 + g.high)); }
    let (mx, my, mr) = (g.fw * 0.80, g.fh * 0.17, g.m * 0.060);
    let moon = mix(ink(&l, 0.9), WHITE, 0.55);
    g.glow(mx, my, mr * 4.5, moon, 0.16 + g.bass * 0.16);
    g.round(mx, my, mr, 1.0, |d| dim(moon, 0.95 - d * d * 0.22), true);
    for k in 0..4 { let a = k as f32 * 1.9; g.round(mx + a.cos() * mr * 0.45, my + a.sin() * mr * 0.4, mr * (0.14 + 0.05 * k as f32), 0.13, |_| BLACK, true); }
    // дома: дальний ряд — силуэты, ближний — с окнами
    if m.a.len() != 4096 { m.a = vec![0.0; 4096]; }
    for layer in 0..2 {
        let near = layer as f32;
        let n = if layer == 0 { 22 } else { g.many(13.0, 9, 20) as i32 };
        let w = g.fw / n as f32;
        for i in 0..n {
            let (h, k) = (hash(i, 91 + layer), hash(i, 95 + layer));
            let u = (i as f32 + 0.5) / n as f32;
            let tall = water * (0.24 + h * 0.38 + near * 0.06);
            let (x0, x1) = (i as f32 * w + w * (0.03 + k * 0.06), (i + 1) as f32 * w - w * (0.03 + h * 0.07));
            let top = water - tall;
            let base = dim(ink(&l, 0.10 + near * 0.05), 0.09 - near * 0.045);
            let edge = dim(ink(&l, 0.45), 0.10 + near * 0.08);
            g.slab(x0, top, x1, water, 0.0, 1.0, true, |x, y| mix(base, edge, step(0.90, 1.0, x) * 0.7 + step(1.5, 0.0, (1.0 - y) * tall) + (1.0 - near) * (1.0 - y) * 0.35));
            if h > 0.60 {
                let ax = (x0 + x1) * 0.5;
                g.stick(ax, top, ax, top - tall * 0.16, 0.5 * g.u, edge, 1.0);
                let c = if g.own { hex(0xFF3B30) } else { ink(&l, 0.9) };
                g.star(ax, top - tall * 0.16, 1.1 * g.u, c, 0.35 + g.kick * 1.1);
            }
            if layer == 0 {
                for q in 0..5 { let a = hash(i * 7 + q, 99); if a > 0.4 { g.disc(x0 + (x1 - x0) * a, top + tall * hash(q, i + 100) * 0.7 + 3.0, 0.5 * g.u, ink(&l, 0.8), 0.35); } }
                continue;
            }
            let v = g.band(u * 0.9);
            let (cols, rows) = (((x1 - x0) / (6.4 * g.u)).max(2.0) as i32, (tall / (7.4 * g.u)).max(3.0) as i32);
            let (cw, ch) = ((x1 - x0) / cols as f32, tall / rows as f32);
            for r in 0..rows - 1 { for c in 0..cols {
                let q = hash(i * 131 + c, r * 17 + 7);
                let id = ((i * 211 + r * 23 + c) as usize) & 4095;
                // окна загораются снизу вверх, как столбик эквалайзера, и ещё живут своей жизнью
                let lit = (v * 1.12 * rows as f32 - r as f32).clamp(0.0, 1.0) * (0.55 + q * 0.6);
                let home = if q > 0.80 { 0.30 } else { 0.035 };
                m.a[id] += (lit.max(home) - m.a[id]) * (1.0 - (-g.dt * if lit > m.a[id] { 22.0 } else { 5.0 }).exp());
                let k = m.a[id];
                let col = mix(ink(&l, 0.35 + r as f32 / rows as f32 * 0.6), WHITE, k * 0.25);
                let (wx, wy) = (x0 + (c as f32 + 0.22) * cw, water - (r as f32 + 0.80) * ch);
                g.slab(wx, wy, wx + cw * 0.56, wy + ch * 0.52, 0.6 * g.u, 1.0, false, |_, _| dim(col, k * 1.25));
            } }
        }
    }
    // вода: всё, что выше, вверх ногами и с рябью
    for y in water as usize..g.h {
        let d = y as f32 - water;
        let f = d / (g.fh - water);
        let wave = (sin(d * 0.75 / g.u + g.t * 3.4) + sin(d * 0.31 / g.u - g.t * 2.1)) * (0.6 + f * 3.4) * g.u;
        let sy = (water - 1.0 - d * 1.9).max(0.0) as usize;
        for x in 0..g.w {
            let sx = (x as f32 + wave + (noise(x as f32 * 0.05, d * 0.6 + g.t * 2.0) - 0.5) * 5.0 * g.u * f).clamp(0.0, g.fw - 1.0) as usize;
            let p = g.px[sy * g.w + sx];
            g.put(y * g.w + x, dim([p[0], p[1], p[2]], 0.62 - f * 0.34), 1.0);
        }
    }
    let c = ink(&l, 0.7);
    g.slab(0.0, water - 0.5 * g.u, g.fw, water + 0.5 * g.u, 0.0, 0.35, false, |_, _| c);
}

/// Медузы плывут толчками в такт, щупальца тянутся следом.
pub fn jelly(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let l = inks(g, 0.02, 1.0);
    for y in 0..g.h {
        let f = y as f32 / g.fh;
        let c = dim(ink(&l, 0.15), 0.10 * (1.0 - f) + 0.02 + g.level * 0.04 * (1.0 - f));
        g.wash(y, c);
    }
    let n = g.many(4.0, 2, 8);
    while m.parts.len() < n {
        let i = m.parts.len() as f32;
        let (x, own, tone) = ((i + 0.5) / n as f32 + g.any() * 0.05, g.rnd() * TAU, (i * 0.37).fract());
        m.parts.push(Part { x, y: 0.35 + g.rnd() * 0.45, own, tone, size: if m.parts.is_empty() { 1.0 } else { 0.42 + g.rnd() * 0.4 }, ..Default::default() });
    }
    m.parts.truncate(n);
    if m.parts[0].size == 1.0 && m.parts[0].full == 0.0 { m.parts[0].x = 0.5; m.parts[0].full = 1.0; }
    for i in 0..n {
        let u = (0.04 + m.parts[i].tone * 0.6).min(0.9);
        let v = g.band(u).max(g.bass * 0.7);
        let (beat, dt, t) = (g.beat, g.dt, g.t);
        let p = &mut m.parts[i];
        // купол сжимается ударом и расправляется
        if beat { p.life = 1.0; p.vy = (p.vy - 0.035 - v * 0.045).max(-0.13); }
        p.life = (p.life - dt * 1.9).max(0.0);
        p.vy += (0.030 - p.vy) * dt * 1.7;
        p.y += p.vy * dt;
        p.x += sin(t * 0.35 + p.own) * 0.012 * dt;
        if p.y < -0.25 { p.y = 1.25; }
        if p.y > 1.30 { p.y = 1.30; p.vy = -0.08; }
        let p = *p;
        let squeeze = (sin(p.life * PI) * 0.30 + 0.05 * sin(t * 1.7 + p.own)).clamp(-0.1, 0.4);
        let r = g.m * 0.155 * p.size;
        let (rx, ry) = (r * (1.0 - squeeze * 0.8), r * (0.80 + squeeze * 0.75));
        let (x, y) = (p.x * g.fw + sin(t * 0.5 + p.own) * 6.0 * g.u, p.y * g.fh);
        let lean = sin(t * 0.5 + p.own) * 0.14;
        let (body, rim, hot) = (ink(&l, 0.20 + p.tone * 0.45), ink(&l, 0.55 + p.tone * 0.35), ink(&l, 0.98));
        g.glow(x, y, r * 2.4, body, 0.16 + v * 0.42);
        // щупальца: волна бежит вниз
        for k in 0..13 {
            let f = k as f32 / 12.0 * 2.0 - 1.0;
            let long = r * (1.9 + 1.5 * hash(k, i as i32 + 3));
            let pts: Vec<(f32, f32)> = (0..=22).map(|j| {
                let q = j as f32 / 22.0;
                let w = sin(q * 6.5 - t * (2.2 + v) + f * 2.0 + p.own) * r * (0.05 + q * 0.18);
                (x + f * rx * (0.86 - q * 0.38) + w + lean * q * long * 0.5, y + ry * 0.12 * (1.0 - f * f) + q * long * (1.0 - squeeze * 0.35))
            }).collect();
            let main = k % 3 == 0;
            g.trace(&pts, false, if main { 0.85 } else { 0.4 } * g.u, |s| dim(rim, (1.0 - s).powf(1.4) * (0.35 + v * 0.7) * if main { 1.0 } else { 0.7 }));
            if main { let q = ((t * 0.5 + hash(k, 5)).fract() * 22.0) as usize; g.star(pts[q].0, pts[q].1, 0.8 * g.u, hot, (0.4 + v) * (1.0 - q as f32 / 24.0)); }
        }
        // оборки внутри
        for k in 0..4 {
            let f = k as f32 / 3.0 * 2.0 - 1.0;
            let pts: Vec<(f32, f32)> = (0..=26).map(|j| { let q = j as f32 / 26.0; (x + f * rx * 0.30 + sin(q * 15.0 - t * 2.6 + k as f32) * r * (0.10 - q * 0.03) + lean * q * r, y + q * r * 1.75) }).collect();
            g.trace(&pts, false, 2.6 * g.u * (r / (g.m * 0.155)), |s| dim(body, (1.0 - s) * (0.16 + v * 0.30)));
        }
        // купол
        let (x0, x1) = ((x - rx - 2.0).max(0.0) as usize, ((x + rx + 2.0).max(0.0) as usize).min(g.w));
        for yy in (y - ry - 2.0).max(0.0) as usize..((y + ry * 0.34).max(0.0) as usize).min(g.h) {
            for xx in x0..x1 {
                let (dx, dy) = ((xx as f32 + 0.5 - x) / rx, (yy as f32 + 0.5 - y) / ry);
                let frill = 0.16 + 0.045 * sin(dx * 24.0 + t * 1.5);
                let low = frill * (1.0 - dx * dx);
                let d = if dy <= 0.0 { (dx * dx + dy * dy).sqrt() } else { dx.abs().max(0.0).hypot(0.0) + dy * 0.2 };
                let inside = ((1.0 - d) * r + 0.5).clamp(0.0, 1.0) * ((low - dy) * ry + 0.5).clamp(0.0, 1.0);
                if inside <= 0.0 { continue; }
                let e = d * d;
                let veins = (cos(dx.atan2(-dy + 0.25) * 16.0) * 0.5 + 0.5).powi(5) * step(0.15, 0.75, d);
                let spots = step(0.70, 0.86, noise(dx * 7.0 + p.own * 9.0, dy * 7.0 + 30.0)) * (1.0 - e);
                let q = yy * g.w + xx;
                g.lit(q, body, inside * (0.10 + e * e * 0.55 + v * 0.22));
                g.lit(q, rim, inside * (e * e * e * 0.62 + veins * 0.24 + step(0.05, 0.0, (low - dy).abs()) * 0.5));
                g.lit(q, hot, inside * (spots * (0.18 + v * 0.55) + (1.0 - d * 1.7).max(0.0).powi(2) * v * 0.75));
            }
        }
        g.glow(x - rx * 0.38, y - ry * 0.55, r * 0.30, WHITE, 0.24);
    }
    // планктон
    for i in 0..(70.0 * g.dens) as i32 {
        let (a, b, c) = (hash(i, 111), hash(i, 112), hash(i, 113));
        let y = (b - g.t * (0.008 + c * 0.02)).rem_euclid(1.0) * g.fh;
        let x = a * g.fw + sin(g.t * 0.6 + a * 9.0) * 6.0 * g.u;
        let v = g.band(c * 0.9);
        g.disc(x, y, (0.35 + c * 0.6) * g.u, ink(&l, 0.6 + c * 0.4), (0.12 + v * 0.8) * (0.6 + 0.4 * sin(g.t * 2.0 + a * 20.0)));
    }
}
