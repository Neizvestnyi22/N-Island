//! Частицы: искры, огонь, пузыри, фейерверк, поток.

use super::pen::*;
use super::{Mem, Part};
use std::f32::consts::TAU;

fn live(parts: &mut Vec<Part>, dt: f32, max: usize) {
    for p in parts.iter_mut() { p.life -= dt; }
    parts.retain(|p| p.life > 0.0 && (p.x + p.y).is_finite());
    if parts.len() > max { let n = parts.len() - max; parts.drain(..n); }
}

pub fn particles(g: &mut G, m: &mut Mem) {
    g.fade(0.62);
    let rate = (30.0 + g.level * 420.0) * g.dens * g.dt + if g.beat { 90.0 * g.punch } else { 0.0 };
    for _ in 0..rate as usize {
        let (a, s, life) = (g.rnd() * TAU, 0.10 + g.rnd().powi(2) * (0.35 + g.level * 0.7) + if g.beat { 0.18 } else { 0.0 }, 0.8 + g.rnd() * 1.5);
        let (tone, size) = (g.rnd(), 0.5 + g.rnd().powi(3) * 1.8);
        m.parts.push(Part { x: g.cx, y: g.cy, vx: a.cos() * s * g.m, vy: a.sin() * s * g.m, life, full: life, size, tone, ..Default::default() });
    }
    live(&mut m.parts, g.dt, 1500);
    let drag = (-g.dt * 0.9).exp();
    for i in 0..m.parts.len() {
        let mut p = m.parts[i];
        // лёгкий завихряющийся ветер
        let (nx, ny) = (noise(p.x * 0.012 + g.t * 0.3, p.y * 0.012) - 0.5, noise(p.x * 0.012, p.y * 0.012 + g.t * 0.3 + 40.0) - 0.5);
        p.vx = (p.vx + nx * g.m * 0.55 * g.dt) * drag;
        p.vy = (p.vy + ny * g.m * 0.55 * g.dt) * drag;
        let (ox, oy) = (p.x, p.y);
        p.x += p.vx * g.dt; p.y += p.vy * g.dt;
        m.parts[i] = p;
        let k = p.life / p.full;
        let c = g.pal(p.tone * 0.85 + 0.15);
        g.line2(p.x, p.y, ox - p.vx * 0.02, oy - p.vy * 0.02, p.size * 0.55 * g.u, c, BLACK, k * 0.9);
        if p.size > 1.4 { g.star(p.x, p.y, p.size * 0.6 * g.u, c, k * 0.6); }
    }
    if g.beat { m.more.push(Part { x: 0.0, life: 1.0, full: 1.0, ..Default::default() }); }
    live(&mut m.more, g.dt * 1.4, 6);
    for p in m.more.clone() { let c = g.pal(0.9); g.ring(g.cx, g.cy, (1.0 - p.life).sqrt() * g.m * 0.5, 1.0 * g.u, c, p.life * p.life * 0.22); }
    let (c, b) = (g.pal(0.35), g.bass);
    g.glow(g.cx, g.cy, g.m * (0.08 + b * 0.13), c, 0.12 + b * 0.25);
    g.glow(g.cx, g.cy, g.m * 0.03, WHITE, 0.15 + b * 0.3);
}

/// Угольки над пламенем; само пламя — `shade::fire`.
pub fn coals(g: &mut G, m: &mut Mem) {
    for _ in 0..((g.level * 60.0 * g.dens) * g.dt + g.rnd() + if g.beat { 14.0 * g.punch } else { 0.0 }) as usize {
        let (x, vy, life, vx, size) = (g.rnd(), -(0.35 + g.rnd() * 0.55) * g.fh, 1.0 + g.rnd() * 1.4, g.any() * 0.05 * g.fw, 0.5 + g.rnd() * 0.8);
        m.parts.push(Part { x: x * g.fw, y: g.fh * 0.95, vx, vy, life, full: life, size, own: x * 40.0, ..Default::default() });
    }
    live(&mut m.parts, g.dt, 240);
    for p in &mut m.parts {
        p.vy *= (-g.dt * 0.5).exp();
        p.x += (p.vx + sin(p.own + g.t * 5.0) * g.m * 0.10) * g.dt;
        p.y += p.vy * g.dt;
    }
    for p in m.parts.clone() {
        let k = (p.life / p.full).min(1.0);
        let c = if g.own { mix(hex(0xFF5510), hex(0xFFE090), k) } else { g.pal(0.6 + k * 0.4) };
        g.star(p.x, p.y, p.size * g.u, c, k);
    }
}

pub fn bubbles(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let (deep, light) = (g.pal(0.08), g.pal(0.55));
    // толща воды и лучи сверху
    g.rows(|g, y, line| {
        let v = y as f32 / g.fh;
        for (x, p) in line.iter_mut().enumerate() {
            let u = x as f32 / g.fw;
            let ray = noise((u + v * 0.35) * 7.0 + g.t * 0.12, g.t * 0.10) * noise((u + v * 0.22) * 15.0 - g.t * 0.10, 4.0);
            let (k, d) = ((1.0 - v).powi(2) * ray * (0.35 + g.level * 0.8) * 0.55, 0.10 + (1.0 - v) * 0.10);
            for n in 0..3 { p[n] += light[n] * k + deep[n] * d; }
        }
    });
    let n = (14.0 + g.level * 90.0) * g.dens * g.dt + g.rnd();
    for _ in 0..n as usize {
        let u = g.rnd();
        let v = g.band(u * 0.9);
        if v < 0.06 || g.rnd() > v * 1.7 { continue; }
        let size = (2.0 + g.rnd().powi(2) * 9.0 * (1.2 - u * 0.7) + v * 5.0) * g.u;
        let own = g.rnd() * TAU;
        m.parts.push(Part { x: u * g.fw, y: g.fh + size, vy: -(0.10 + 0.9 * v * 0.35) * g.fh - size * 1.6, life: 9.0, size, tone: u, own, ..Default::default() });
    }
    if m.parts.len() > 260 { m.parts.drain(..40); }
    for p in &mut m.parts {
        p.life -= g.dt;
        p.y += p.vy * g.dt;
        p.x += sin(p.own + g.t * 2.4) * p.size * 0.9 * g.dt;
        if p.y < g.fh * 0.05 { p.life = 0.0; for k in 0..5 { m.more.push(Part { x: p.x, y: p.y, own: k as f32 * 1.26, life: 0.4, size: p.size, tone: p.tone, ..Default::default() }); } }
    }
    m.parts.retain(|p| p.life > 0.0);
    live(&mut m.more, g.dt, 90);
    for p in m.parts.clone() {
        let c = g.pal(0.30 + p.tone * 0.65);
        let r = p.size * (1.0 + g.bass * 0.10);
        let squash = 1.0 + 0.07 * sin(g.t * 6.0 + p.own);
        // плёнка пузыря: светлая у края, радужная
        let film = g.pal((p.tone + 0.35).fract());
        g.round(p.x, p.y, r, 1.0, |d| { let e = d * d * d; mix(dim(c, 0.05 + e * 0.52), dim(film, e * 0.55), 0.35 + d * 0.2) }, false);
        g.ring(p.x, p.y, r * 0.965, 0.4 * g.u, mix(c, WHITE, 0.4), 0.55);
        g.glow(p.x - r * 0.36, p.y - r * 0.42 * squash, r * 0.34, WHITE, 0.85);
        g.glow(p.x + r * 0.40, p.y + r * 0.44, r * 0.26, c, 0.55);
    }
    for p in m.more.clone() {
        let k = p.life / 0.4;
        let (c, r) = (g.pal(0.4 + p.tone * 0.5), p.size * (1.0 + (1.0 - k) * 1.2));
        g.line(p.x + p.own.cos() * r, p.y + p.own.sin() * r, p.x + p.own.cos() * (r + 3.0 * g.u), p.y + p.own.sin() * (r + 3.0 * g.u), 0.5 * g.u, c, k);
    }
}

pub fn fountain(g: &mut G, m: &mut Mem) {
    g.fade(0.30);
    let (jets, pool) = (9, g.fh * 0.88);
    let power = g.fh * 1.95; // ускорение падения
    for j in 0..jets {
        let u = (j as f32 + 0.5) / jets as f32;
        let e = (u * 2.0 - 1.0).abs();
        let v = g.band(e * 0.85);
        let high = (v * 0.80 + 0.03 + g.kick * 0.06) * pool * (1.0 - e * 0.25);
        let up = (2.0 * power * high).sqrt();
        let n = ((50.0 + v * 300.0) * g.dens * g.dt + g.rnd()) as usize;
        for _ in 0..n {
            let (vx, k, size, tone) = (g.any() * g.fw * 0.022 * (1.0 + v), 0.93 + g.rnd() * 0.09, 0.4 + g.rnd() * 0.75, u);
            m.parts.push(Part { x: u * g.fw, y: pool, vx, vy: -up * k, life: 4.0, full: 4.0, size, tone, own: v, ..Default::default() });
        }
        let c = g.pal(0.12 + u * 0.8);
        g.glow(u * g.fw, pool - high * 0.3, g.m * (0.06 + v * 0.08), c, v * 0.16);
        g.glow(u * g.fw, pool, g.m * 0.05, c, 0.10 + v * 0.35);
    }
    let mut drops = Vec::new();
    for p in &mut m.parts {
        p.vy += power * g.dt;
        p.x += p.vx * g.dt; p.y += p.vy * g.dt;
        if p.y > pool && p.vy > 0.0 { p.life = 0.0; if p.size > 0.9 { drops.push(*p); } }
    }
    for p in drops { m.more.push(Part { life: 0.9, full: 0.9, ..p }); }
    live(&mut m.parts, g.dt, 2600);
    live(&mut m.more, g.dt, 70);
    for i in 0..m.parts.len() {
        let p = m.parts[i];
        let c = g.pal(0.12 + p.tone * 0.8);
        let slow = 1.0 - (p.vy.abs() / (g.fh * 1.6)).min(1.0);
        g.line2(p.x, p.y, p.x - p.vx * 0.022, p.y - p.vy * 0.022, p.size * 0.6 * g.u, mix(c, WHITE, 0.25 + slow * 0.4), dim(c, 0.2), 0.30 + slow * 0.35);
        // отражение в воде
        let d = pool - p.y;
        if d > 0.0 && d < (g.fh - pool) * 2.4 && i % 2 == 0 { g.disc(p.x + sin(d * 0.3 + g.t * 5.0) * g.u, pool + d * 0.4, p.size * 0.6 * g.u, c, 0.14); }
    }
    for p in m.more.clone() {
        let k = 1.0 - p.life / p.full;
        let c = g.pal(0.12 + p.tone * 0.8);
        let r = (2.0 + k * 13.0) * g.u;
        let pts: Vec<(f32, f32)> = (0..20).map(|i| { let a = i as f32 / 20.0 * TAU; (p.x + a.cos() * r, pool + 2.0 * g.u + a.sin() * r * 0.24) }).collect();
        g.trace(&pts, true, 0.4 * g.u, |_| dim(c, (1.0 - k) * 0.42));
    }
    let c = g.pal(0.5);
    g.slab(0.0, pool, g.fw, pool + 0.8 * g.u, 0.0, 0.22, false, |x, _| dim(c, 1.0 - x * x * 0.7));
    g.slab(0.0, pool, g.fw, g.fh, 0.0, 0.05, false, |_, y| dim(c, y));
}

pub fn starburst(g: &mut G, m: &mut Mem) {
    g.fade(0.38);
    m.turn += g.dt * (0.08 + g.mid * 0.30);
    let n = g.many(96.0, 48, 190);
    for i in 0..n {
        let f = i as f32 / n as f32;
        let e = (f * 2.0 - 1.0).abs();
        let v = g.band(e * 0.9);
        let a = f * TAU + m.turn;
        let (r0, r1) = (g.m * 0.045, g.m * (0.06 + v * 0.42 * (0.72 + 0.28 * hash(i as i32, 3))));
        let c = g.pal(0.15 + e * 0.8);
        g.line2(g.cx + a.cos() * r0, g.cy + a.sin() * r0, g.cx + a.cos() * r1, g.cy + a.sin() * r1, (0.45 + v * 0.75) * g.u, mix(c, WHITE, 0.25), dim(c, 0.10), 0.30 + v * 0.48);
        if v > 0.3 { g.star(g.cx + a.cos() * r1, g.cy + a.sin() * r1, (0.5 + v * 0.7) * g.u, c, v * 0.45); }
    }
    if g.beat {
        for _ in 0..(56.0 * g.punch * g.dens.sqrt()) as usize {
            let (a, s, life, tone) = (g.rnd() * TAU, g.m * (0.30 + g.rnd() * 0.85), 0.7 + g.rnd() * 0.9, g.rnd());
            m.parts.push(Part { x: g.cx, y: g.cy, vx: a.cos() * s, vy: a.sin() * s, life, full: life, tone, ..Default::default() });
        }
    }
    live(&mut m.parts, g.dt, 500);
    for p in &mut m.parts { let d = (-g.dt * 1.7).exp(); p.vx *= d; p.vy *= d; p.x += p.vx * g.dt; p.y += p.vy * g.dt; }
    for p in m.parts.clone() {
        let (k, c) = (p.life / p.full, g.pal(0.4 + p.tone * 0.6));
        g.line2(p.x, p.y, p.x - p.vx * 0.05, p.y - p.vy * 0.05, 0.7 * g.u, c, BLACK, k);
    }
    // четырёхлучевой блик
    let (c, k) = (g.pal(0.95), 0.18 + g.bass * 0.4 + g.kick * 0.3);
    for (dx, dy) in [(1.0f32, 0.0f32), (0.0, 1.0)] {
        for s in [1.0, -1.0] { g.line2(g.cx, g.cy, g.cx + dx * s * g.m * (0.2 + k * 0.4), g.cy + dy * s * g.m * (0.14 + k * 0.28), 0.8 * g.u, dim(c, k), BLACK, 1.0); }
    }
    g.glow(g.cx, g.cy, g.m * (0.07 + g.bass * 0.08), c, k * 0.7);
}

pub fn comets(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let want = g.many(13.0, 6, 30);
    while m.parts.len() < want || g.beat && m.parts.len() < want + 8 {
        let (r, a, tilt, tone, size) = (0.13 + g.rnd() * 0.36, g.rnd() * TAU, g.any() * 0.9, g.rnd(), 0.8 + g.rnd() * 1.1);
        let vx = if g.rnd() > 0.35 { 1.0 } else { -1.0 };
        m.parts.push(Part { x: r, y: a, z: tilt, vx, tone, size, life: 6.0 + g.rnd() * 9.0, full: 1.0, ..Default::default() });
        if m.parts.len() > want { break; }
    }
    for i in 0..70 {
        let c = g.pal(0.9);
        g.disc(hash(i, 11) * g.fw, hash(i, 12) * g.fh, 0.45 * g.u, c, (0.08 + 0.30 * hash(i, 13)) * (0.5 + g.high));
    }
    for p in &mut m.parts {
        let v = g.bands[(4.0 + p.tone * 40.0) as usize];
        p.life -= g.dt;
        p.y += p.vx * g.dt * (0.55 + v * 3.4) * 0.30 / p.x.max(0.1);
    }
    m.parts.retain(|p| p.life > 0.0);
    for p in m.parts.clone() {
        let v = g.band(p.tone * 0.8);
        let c = g.pal(0.10 + p.tone * 0.85);
        let a = p.life.min(1.0);
        let wide = (g.fw / g.fh).clamp(1.0, 1.9);
        let at = |b: f32| {
            let (x, y) = (b.cos() * p.x * g.m * wide, b.sin() * p.x * g.m * 0.72);
            let (ct, st) = (p.z.cos(), p.z.sin());
            (g.cx + x * ct - y * st * 0.6, g.cy + x * st * 0.35 + y * ct)
        };
        let long = 0.5 + v * 1.5;
        let pts: Vec<(f32, f32)> = (0..=34).map(|i| at(p.y - p.vx * long * i as f32 / 34.0)).collect();
        g.trace(&pts, false, p.size * 2.3 * g.u, |t| dim(c, (1.0 - t).powi(3) * 0.20 * a));
        g.trace(&pts, false, p.size * 0.8 * g.u, |t| dim(mix(c, WHITE, 0.3 * (1.0 - t)), (1.0 - t).powi(2) * 0.85 * a));
        g.star(pts[0].0, pts[0].1, p.size * (1.4 + v * 1.2) * g.u, c, a);
    }
    let c = g.pal(0.6);
    g.glow(g.cx, g.cy, g.m * (0.09 + g.bass * 0.10), c, 0.25 + g.bass * 0.6);
    g.round(g.cx, g.cy, g.m * (0.018 + g.bass * 0.014), 1.0, |d| mix(WHITE, c, d), false);
}

/// Протуберанцы для затмения.
pub fn prominences(g: &mut G, m: &mut Mem) {
    if g.beat {
        for _ in 0..(2.0 * g.punch).ceil() as usize { let (own, size) = (g.rnd() * TAU, 0.5 + g.rnd()); m.parts.push(Part { own, size, life: 1.5, full: 1.5, ..Default::default() }); }
    }
    live(&mut m.parts, g.dt, 12);
    let r0 = g.m * 0.5 * (0.40 + g.bass * 0.025);
    for p in m.parts.clone() {
        let k = p.life / p.full;
        let (rise, open) = (sin((1.0 - k) * std::f32::consts::PI) * g.m * 0.075 * p.size, 0.10 + 0.08 * p.size);
        let pts: Vec<(f32, f32)> = (0..=22).map(|i| {
            let q = i as f32 / 22.0;
            let (a, r) = (p.own + (q * 2.0 - 1.0) * open, r0 + sin(q * std::f32::consts::PI).powf(0.7) * rise);
            (g.cx + a.cos() * r, g.cy + a.sin() * r)
        }).collect();
        let c = g.pal(0.75);
        g.neon(&pts, false, 0.9 * g.u, k * 0.9, |_| c);
    }
}

/// Искры, которые портал втягивает и выбрасывает.
pub fn embers(g: &mut G, m: &mut Mem) {
    let n = (g.level * 80.0 * g.dens * g.dt + g.rnd() * 0.8 + if g.beat { 26.0 * g.punch } else { 0.0 }) as usize;
    for _ in 0..n {
        let (own, vx, life, tone) = (g.rnd() * TAU, g.any(), 0.9 + g.rnd() * 1.2, g.rnd());
        m.parts.push(Part { x: 0.28 + g.rnd() * 0.02, own, vx, life, full: life, tone, ..Default::default() });
    }
    live(&mut m.parts, g.dt, 320);
    for p in &mut m.parts { p.own += g.dt * 1.7; p.x += g.dt * (0.05 + p.vx * 0.10 + if p.vx > 0.0 { 0.05 } else { -0.05 }); }
    for p in m.parts.clone() {
        if p.x < 0.02 { continue; }
        let k = p.life / p.full;
        let at = |a: f32, r: f32| (g.cx + a.cos() * r * g.m, g.cy + a.sin() * r * g.m);
        let (a, b) = (at(p.own, p.x), at(p.own - 0.10, p.x - p.vx * 0.012));
        let c = g.pal(0.5 + p.tone * 0.5);
        g.line2(a.0, a.1, b.0, b.1, 0.6 * g.u, c, BLACK, k);
    }
}

pub fn fireworks(g: &mut G, m: &mut Mem) {
    g.fade(0.70);
    m.clock -= g.dt;
    let fall = g.fh * 0.42;
    if (g.beat && m.more.len() < 9) || (m.clock <= 0.0 && g.level > 0.03) {
        m.clock = 0.62 - g.level * 0.35;
        let high = g.fh * (0.45 + g.rnd() * 0.37);
        let (x, vx, tone, own) = (g.fw * (0.12 + g.rnd() * 0.76), g.any() * g.fw * 0.05, g.rnd(), g.rnd());
        m.more.push(Part { x, y: g.fh, vx, vy: -(2.0 * g.fh * 0.9 * high).sqrt(), life: 9.0, tone, own, ..Default::default() });
    }
    let mut boom = Vec::new();
    for p in &mut m.more {
        let (ox, oy) = (p.x, p.y);
        p.vy += g.fh * 0.9 * g.dt;
        p.x += p.vx * g.dt; p.y += p.vy * g.dt;
        let c = g.pal(0.95);
        g.line2(p.x, p.y, ox, oy, 0.8 * g.u, c, dim(c, 0.2), 0.8);
        if p.vy > -g.fh * 0.10 { p.life = 0.0; boom.push(*p); }
    }
    m.more.retain(|p| p.life > 0.0);
    for b in boom {
        let n = (170.0 * g.dens.sqrt() * (0.7 + g.bass * 0.6)) as usize;
        let kind = (b.own * 4.0) as i32;
        let force = g.m * (0.30 + g.bass * 0.24);
        for i in 0..n {
            let a = i as f32 / n as f32 * TAU;
            let s = match kind {
                0 => force * (1.0 - g.rnd().powi(2) * 0.85),                   // шар
                1 => force * (0.50 + 0.50 * (a * 2.5).cos().abs()) * (0.25 + 0.75 * g.rnd().sqrt()), // звезда
                2 => force * if i & 1 == 0 { 1.0 } else { 0.52 },              // два кольца
                _ => force * (0.45 + g.rnd() * 0.55),                          // ива: падает долго
            };
            let life = if kind == 3 { 2.6 } else { 1.3 + g.rnd() * 0.8 };
            let tone = if kind == 2 && i & 1 == 1 { (b.tone + 0.4).fract() } else { b.tone };
            m.parts.push(Part { x: b.x, y: b.y, vx: a.cos() * s, vy: a.sin() * s, life, full: life, tone, own: kind as f32, size: g.rnd(), ..Default::default() });
        }
        let c = g.pal(b.tone);
        g.glow(b.x, b.y, g.m * 0.30, c, 0.55);
        g.glow(b.x, b.y, g.m * 0.07, WHITE, 1.3);
    }
    live(&mut m.parts, g.dt, 2400);
    for i in 0..m.parts.len() {
        let mut p = m.parts[i];
        let d = (-g.dt * 1.35).exp();
        p.vx *= d; p.vy = p.vy * d + fall * g.dt * if p.own == 3.0 { 0.9 } else { 0.5 };
        let (ox, oy) = (p.x, p.y);
        p.x += p.vx * g.dt; p.y += p.vy * g.dt;
        m.parts[i] = p;
        let k = p.life / p.full;
        let c = mix(g.pal(0.10 + p.tone * 0.88), WHITE, (k - 0.75).max(0.0) * 2.4);
        // под конец искры потрескивают
        let blink = if k < 0.4 && hash(i as i32, (g.t * 18.0) as i32) > 0.55 { 1.8 } else { 1.0 };
        g.line2(p.x, p.y, ox, oy, (0.5 + p.size * 0.5) * g.u, c, dim(c, 0.4), k.sqrt() * blink);
    }
    // крыши и отсвет на них
    let c = g.pal(0.4);
    for i in 0..26 {
        let (x, h) = (i as f32 / 26.0 * g.fw, (0.03 + hash(i, 41) * 0.075) * g.fh);
        g.slab(x, g.fh - h, x + g.fw / 26.0 + 1.0, g.fh, 0.0, 1.0, true, |_, y| dim(c, 0.025 + y * 0.03));
        if hash(i, 42) > 0.5 { g.disc(x + 4.0 * g.u, g.fh - h * 0.5, 0.6 * g.u, WHITE, 0.25); }
    }
}

pub fn rainfall(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let floor = g.fh * 0.86;
    let slant = 0.10;
    let n = (70.0 + g.level * 260.0) * g.dens * g.dt + g.rnd();
    for _ in 0..n as usize {
        let u = g.rnd();
        let v = g.band(u * 0.92);
        if g.rnd() > 0.08 + v * 1.4 { continue; }
        let z = 0.35 + g.rnd() * 0.65;
        m.parts.push(Part { x: u * g.fw + slant * g.fh * -0.9, y: -g.fh * 0.15, z, vy: g.fh * (1.05 + v * 0.9) * (0.5 + z * 0.6), life: 3.0, tone: u, own: v, ..Default::default() });
    }
    // туман у земли и фонари
    let (fog, lamp) = (g.pal(0.3), g.pal(0.95));
    g.slab(0.0, g.fh * 0.45, g.fw, floor, 0.0, 0.05 + g.level * 0.09, false, |_, y| dim(fog, (1.0 - y) * (1.0 - y)));
    for k in 0..4 {
        let x = g.fw * (0.14 + k as f32 * 0.24);
        g.glow(x, g.fh * 0.34, g.m * (0.17 + g.bass * 0.06), lamp, 0.13 + g.bass * 0.22);
        g.disc(x, g.fh * 0.34, 1.8 * g.u, WHITE, 0.8);
        g.line(x, g.fh * 0.34, x, floor, 0.6 * g.u, fog, 0.16);
        g.slab(x - 5.0 * g.u, floor, x + 5.0 * g.u, g.fh, 4.0 * g.u, 0.20 + g.bass * 0.2, false, |q, y| dim(lamp, (1.0 - q * q) * y * (0.6 + 0.4 * sin(y * 30.0 + k as f32 * 1.7))));
    }
    let mut hits = Vec::new();
    for p in &mut m.parts {
        p.y += p.vy * g.dt; p.x += p.vy * slant * g.dt;
        let land = floor + (p.z - 0.6) * (g.fh - floor) * 1.6;
        if p.y > land { p.life = 0.0; p.y = land; hits.push(*p); }
    }
    live(&mut m.parts, g.dt, 900);
    for p in m.parts.clone() {
        let c = g.pal(0.25 + p.tone * 0.7);
        let long = p.vy * (0.022 + p.own * 0.020);
        g.line2(p.x, p.y, p.x - long * slant, p.y - long, (0.25 + p.z * 0.5) * g.u, mix(c, WHITE, 0.35), dim(c, 0.1), 0.22 + p.z * 0.35 + p.own * 0.55);
    }
    for p in hits { m.more.push(Part { life: 0.55, full: 0.55, size: 0.6 + p.own * 1.7, ..p }); }
    live(&mut m.more, g.dt, 150);
    for (i, p) in m.more.clone().iter().enumerate() {
        let k = 1.0 - p.life / p.full;
        let c = g.pal(0.30 + p.tone * 0.7);
        let r = (1.5 + k * 9.0) * p.size * p.z * g.u;
        let pts: Vec<(f32, f32)> = (0..18).map(|j| { let a = j as f32 / 18.0 * TAU; (p.x + a.cos() * r, p.y + a.sin() * r * 0.26) }).collect();
        g.trace(&pts, true, 0.4 * g.u, |_| dim(c, (1.0 - k) * 0.6));
        for s in 0..3 {
            let a = (hash(i as i32, s) - 0.5) * 2.2;
            let (dx, dy) = (a * r * 1.2, -(k * (1.0 - k)) * 26.0 * p.size * g.u * (0.6 + hash(s, i as i32)));
            g.disc(p.x + dx, p.y + dy, 0.55 * g.u, mix(c, WHITE, 0.5), (1.0 - k) * 0.9);
        }
    }
}

pub fn bounce(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(15.0, 8, 30);
    let floor = g.fh * 0.84;
    let grav = g.fh * 2.6;
    let r = (g.fw / n as f32 * 0.32).min(g.m * 0.05);
    if m.parts.len() != n { m.parts = (0..n).map(|i| Part { y: floor - r, tone: i as f32 / (n - 1) as f32, ..Default::default() }).collect(); }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band(u * 0.92);
        let p = &mut m.parts[i];
        p.x = u * g.fw;
        p.vy += grav * g.dt;
        p.y += p.vy * g.dt;
        p.life = (p.life - g.dt * 2.6).max(0.0);
        if p.y > floor - r {
            p.y = floor - r;
            let jump = (2.0 * grav * v * (floor - r * 3.0) * 0.92).sqrt();
            if p.vy > 0.0 || v > p.own + 0.06 { p.life = p.life.max((p.vy / (g.fh * 2.0)).clamp(0.0, 1.0)); p.vy = -jump.max(p.vy * 0.45); }
        }
        p.own += (v - p.own) * 0.25;
    }
    for i in 0..n {
        let p = m.parts[i];
        let c = g.pal(0.08 + p.tone * 0.9);
        let up = ((floor - r - p.y) / (floor - r)).clamp(0.0, 1.0);
        // педаль под мячиком светит громкостью своей частоты
        let w = g.fw / n as f32 * 0.40;
        let k = 0.25 + p.own * 1.0 + p.life * 0.6;
        g.slab(p.x - w, floor, p.x + w, floor + 2.6 * g.u, 1.3 * g.u, k, false, |x, _| dim(c, 1.0 - x * x * 0.5));
        g.slab(p.x - w, floor + 3.0 * g.u, p.x + w, g.fh, 0.0, 0.12 + p.own * 0.32, false, |x, y| dim(c, (1.0 - x * x) * y * y));
        g.slab(p.x - r * 0.45, p.y, p.x + r * 0.45, floor, r * 0.4, 0.07 + p.own * 0.12, false, |x, y| dim(c, (1.0 - x * x) * y));
        let squash = (p.vy / (g.fh * 3.2)).clamp(-0.22, 0.22).abs() - p.life * 0.22 * (1.0 - up * 4.0).max(0.0);
        let (rx, ry) = (r * (1.0 - squash * 0.7), r * (1.0 + squash));
        g.glow(p.x, p.y, r * 2.2, c, 0.20 + p.own * 0.35);
        g.slab(p.x - rx, p.y - ry, p.x + rx, p.y + ry, rx, 1.0, true, |x, y| {
            let z = y * 2.0 - 1.0;
            let l = 0.36 + 0.60 * (0.5 + z * 0.35 - x * 0.22);
            let s = step(0.45, 0.0, (x + 0.36).hypot(z - 0.42)) * 0.8;
            [c[0] * l + s, c[1] * l + s, c[2] * l + s]
        });
    }
}

pub fn constellation(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(74.0, 34, 150);
    while m.parts.len() < n {
        let (x, y, vx, vy, tone, size) = (g.rnd() * g.fw, g.rnd() * g.fh, g.any(), g.any(), g.rnd(), 0.5 + g.rnd().powi(2) * 1.3);
        m.parts.push(Part { x, y, vx, vy, tone, size, ..Default::default() });
    }
    m.parts.truncate(n);
    // дальние звёзды и дымка
    for i in 0..150 {
        let c = g.pal(0.95);
        g.disc(hash(i, 21) * g.fw, hash(i, 22) * g.fh, 0.4 * g.u, c, (0.06 + 0.22 * hash(i, 23)) * (0.6 + 0.4 * sin(g.t * 2.0 + i as f32)) * (0.6 + g.high));
    }
    let haze = g.pal(0.25);
    for k in 0..3 { let f = k as f32; g.glow(g.fw * (0.5 + 0.34 * sin(g.t * 0.07 + f * 2.1)), g.fh * (0.5 + 0.3 * cos(g.t * 0.05 + f)), g.m * 0.5, haze, 0.05 + g.bass * 0.12); }
    let s = g.m * (0.030 + g.level * 0.16);
    for p in &mut m.parts {
        p.x = (p.x + p.vx * s * g.dt).rem_euclid(g.fw);
        p.y = (p.y + p.vy * s * g.dt).rem_euclid(g.fh);
        p.own = g.bands[(2.0 + p.tone * 48.0) as usize];
    }
    let reach = g.m * (0.17 + g.level * 0.12);
    let pts = m.parts.clone();
    for i in 0..pts.len() {
        for j in i + 1..pts.len() {
            let (a, b) = (pts[i], pts[j]);
            let d = (a.x - b.x).hypot(a.y - b.y);
            if d >= reach { continue; }
            let (k, v) = (1.0 - d / reach, a.own.max(b.own));
            let (c0, c1) = (g.pal(0.2 + a.tone * 0.75), g.pal(0.2 + b.tone * 0.75));
            g.line2(a.x, a.y, b.x, b.y, (0.3 + v * 0.35) * g.u, c0, c1, k * (0.16 + v * 0.80));
        }
    }
    for p in pts {
        let c = g.pal(0.2 + p.tone * 0.75);
        let r = p.size * (0.9 + p.own * 2.0) * g.u;
        g.star(p.x, p.y, r, c, 0.55 + p.own * 0.7);
        if p.size > 1.2 { for (dx, dy) in [(1.0f32, 0.0f32), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0)] { g.tail(p.x, p.y, p.x + dx * r * 5.5, p.y + dy * r * 5.5, 0.35 * g.u, c, 0.35 + p.own * 0.6); } }
    }
}

/// Тысячи частиц в невидимых вихрях.
pub fn flow(g: &mut G, m: &mut Mem) {
    g.fade(0.93);
    let n = g.many(900.0, 300, 2200);
    while m.parts.len() < n {
        let (x, y, life, tone) = (g.rnd() * g.fw, g.rnd() * g.fh, 0.5 + g.rnd() * 3.0, g.rnd());
        m.parts.push(Part { x, y, life, full: life, tone, ..Default::default() });
    }
    m.parts.truncate(n);
    m.turn += g.dt * (0.05 + g.mid * 0.16);
    let (q, sp) = (3.0 / g.m, g.m * (0.10 + g.level * 0.42 + g.kick * 0.22));
    let mut parts = std::mem::take(&mut m.parts);
    for p in &mut parts {
        p.life -= g.dt;
        if p.life <= 0.0 || p.x < -9.0 || p.y < -9.0 || p.x > g.fw + 9.0 || p.y > g.fh + 9.0 {
            (p.x, p.y, p.life) = (g.rnd() * g.fw, g.rnd() * g.fh, 1.0 + g.rnd() * 3.0);
            p.full = p.life;
            continue;
        }
        // вихревое поле: поворот шума на четверть оборота, поэтому частицы не слипаются
        let e = 0.12;
        let (nx, ny) = (p.x * q, p.y * q);
        let f = |x: f32, y: f32| noise(x + m.turn, y) + 0.45 * noise(x * 2.1 - m.turn, y * 2.1 + 9.0);
        let (dx, dy) = ((f(nx, ny + e) - f(nx, ny - e)) / e, (f(nx - e, ny) - f(nx + e, ny)) / e);
        let v = g.band(p.tone * 0.88);
        let (ox, oy) = (p.x, p.y);
        p.x += dx * sp * (0.6 + v) * g.dt * 0.55; p.y += dy * sp * (0.6 + v) * g.dt * 0.55;
        let k = (p.life.min(0.5) * 2.0).min((p.full - p.life).min(0.4) * 2.5);
        let c = g.pal(0.06 + p.tone * 0.6 + v * 0.34);
        g.line(p.x, p.y, ox, oy, (0.35 + v * 0.5) * g.u, c, k * (0.11 + v * 0.42));
    }
    m.parts = parts;
}
