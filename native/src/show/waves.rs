//! Волны и кривые.

use super::Mem;
use super::pen::*;
use std::f32::consts::{PI, TAU};

/// Палитра, вынутая из холста: перо занимает его целиком.
fn inks(g: &G, a: f32, b: f32) -> Vec<C> { (0..=64).map(|i| g.pal(a + (b - a) * i as f32 / 64.0)).collect() }
#[inline(always)]
fn ink(l: &[C], t: f32) -> C { l[(t.clamp(0.0, 1.0) * 64.0) as usize] }

fn graticule(g: &mut G, c: C, a: f32) {
    for i in 0..=10 {
        let x = g.fw * i as f32 / 10.0;
        g.line(x, 0.0, x, g.fh, 0.3 * g.u, c, if i == 5 { a * 1.8 } else { a });
    }
    for i in 0..=6 {
        let y = g.fh * i as f32 / 6.0;
        g.line(0.0, y, g.fw, y, 0.3 * g.u, c, if i == 3 { a * 1.8 } else { a });
    }
    for i in 0..=50 {
        let (x, k) = (g.fw * i as f32 / 50.0, if i % 5 == 0 { 3.0 } else { 1.5 } * g.u);
        g.line(x, g.cy - k, x, g.cy + k, 0.3 * g.u, c, a * 1.7);
    }
}

/// Волна начинается там, где звук идёт через ноль вверх: картинка стоит, а не дёргается.
fn steady(g: &G, n: usize) -> Vec<f32> {
    let len = g.wave.len();
    let half = len / 2;
    let start = (1..half).find(|&i| g.wave[i - 1] <= 0.0 && g.wave[i] > 0.0).unwrap_or(0);
    (0..n).map(|i| {
        let f = start as f32 + i as f32 / n as f32 * (len - half - 1) as f32;
        let k = f as usize;
        (g.wave[k] + (g.wave[(k + 1).min(len - 1)] - g.wave[k]) * (f - k as f32)) * g.gain
    }).collect()
}

pub fn scope(g: &mut G, m: &mut Mem) {
    g.fade(0.52);
    let c = g.pal(0.5);
    if m.n % 2 == 0 { graticule(g, c, 0.035); }
    m.n += 1;
    let w = steady(g, 240);
    let l = inks(g, 0.30, 1.0);
    let pts: Vec<(f32, f32)> = w.iter().enumerate().map(|(i, v)| (i as f32 / 239.0 * g.fw, g.cy - v * g.fh * 0.40)).collect();
    // луч ярче там, где он движется медленнее
    let fast: Vec<f32> = (0..240).map(|i| 1.0 / (1.0 + (w[(i + 1).min(239)] - w[i]).abs() * 6.0)).collect();
    let k = 0.55 + g.level * 0.5;
    g.trace(&pts, false, 4.2 * g.u, |t| dim(ink(&l, t), 0.07 * k));
    g.trace(&pts, false, 1.9 * g.u, |t| dim(ink(&l, t), 0.30 * k));
    g.trace(&pts, false, 0.8 * g.u, |t| dim(mix(ink(&l, t), WHITE, 0.5), k * (0.35 + 0.65 * fast[(t * 239.0) as usize])));
}

pub fn crt(g: &mut G, m: &mut Mem) {
    g.fade(0.70);
    let green = if g.own { hex(0x46FF7A) } else { g.pal(0.7) };
    if m.n % 3 == 0 { graticule(g, green, 0.022); }
    m.n += 1;
    let w = steady(g, 220);
    // выпуклое стекло: к краям картинка чуть сжимается
    let bow = |x: f32, y: f32| { let (u, v) = ((x / g.fw - 0.5) * 2.0, (y / g.fh - 0.5) * 2.0); (g.cx + (x - g.cx) * (1.0 - 0.05 * v * v), g.cy + (y - g.cy) * (1.0 - 0.07 * u * u)) };
    let pts: Vec<(f32, f32)> = w.iter().enumerate().map(|(i, v)| bow(i as f32 / 219.0 * g.fw, g.cy - v * g.fh * 0.36)).collect();
    let head = (g.t * 1.4).fract();
    let k = 0.35 + g.level * 0.35;
    let sweep = |t: f32| { let d = (head - t).rem_euclid(1.0); 0.45 + 1.1 * (1.0 - d).powi(6) };
    g.trace(&pts, false, 3.6 * g.u, |t| dim(green, 0.08 * k * sweep(t)));
    g.trace(&pts, false, 1.0 * g.u, |t| dim(mix(green, WHITE, 0.35), k * sweep(t)));
    let p = pts[(head * 219.0) as usize];
    g.star(p.0, p.1, 1.8 * g.u, green, 0.8);
    if m.n % 2 == 0 {
        // спектр мелкими засечками внизу
        for i in 0..32 {
            let u = (i as f32 + 0.5) / 32.0;
            let (x, v) = (g.fw * (0.06 + 0.88 * u), g.band(u) * g.fh * 0.12);
            g.line(x, g.fh * 0.95, x, g.fh * 0.95 - v, 0.6 * g.u, green, 0.22);
        }
    }
}

pub fn ambience(g: &mut G, m: &mut Mem) {
    m.turn += g.dt * (0.35 + g.mid * 1.2);
    let k = g.dt * 60.0;
    g.echo(1.0 + (0.012 + g.bass * 0.020) * k, 0.012 * k * (0.6 + g.mid), 0.945);
    let l = inks(g, 0.1, 1.0);
    for (j, sc) in [(0, 1.0f32), (1, 0.62)] {
        let r0 = g.m * (0.17 + g.level * 0.07) * sc;
        let pts = g.loop_of(180, m.turn * if j == 0 { 1.0 } else { -1.4 }, |f| {
            let e = (f * 2.0 - 1.0).abs(); // без шва
            r0 * (1.0 + g.band(e * 0.8) * 0.75) + g.wav(e) * g.m * 0.05 * sc
        });
        let k = 0.16 + g.level * 0.26 + g.kick * 0.12;
        g.trace(&pts, true, 1.0 * g.u, |t| dim(ink(&l, (t * 2.0 - 1.0).abs()), k));
    }
    if g.beat {
        for _ in 0..14 {
            let (a, r, t) = (g.rnd() * TAU, g.m * (0.15 + g.rnd() * 0.12), g.rnd());
            let c = g.pal(t);
            g.star(g.cx + a.cos() * r, g.cy + a.sin() * r, (0.8 + t) * g.u, c, 0.9 * g.punch.min(1.0));
        }
    }
}

pub fn alchemy(g: &mut G, m: &mut Mem) {
    m.turn += g.dt * (0.18 + g.mid * 0.9);
    let k = g.dt * 60.0;
    g.echo(1.0 + (0.022 + g.bass * 0.03) * k, -0.006 * k, 0.90);
    let arms = 8;
    let n = g.many(15.0, 8, 34);
    for i in 0..n {
        let u = i as f32 / n as f32;
        let v = g.band(u * 0.85);
        if v < 0.03 { continue; }
        let c = g.pal(0.15 + u * 0.85);
        let (r0, r1) = (g.m * (0.03 + u * 0.05), g.m * (0.05 + v * 0.42));
        for s in 0..arms * 2 {
            let side = if s & 1 == 0 { 1.0 } else { -1.0 };
            let a = (s / 2) as f32 / arms as f32 * TAU + m.turn + side * (u * PI / arms as f32);
            let bend = a + side * v * 0.35;
            let (x0, y0, x1, y1) = (g.cx + a.cos() * r0, g.cy + a.sin() * r0, g.cx + bend.cos() * r1, g.cy + bend.sin() * r1);
            g.line2(x0, y0, x1, y1, 0.6 * g.u, dim(c, 0.25), c, 0.13 + v * 0.16);
            g.disc(x1, y1, (0.5 + v * 1.4) * g.u, c, 0.28 + v * 0.3);
        }
    }
    let c = g.pal(0.95);
    g.glow(g.cx, g.cy, g.m * (0.05 + g.bass * 0.09), c, 0.10 + g.bass * 0.35);
}

pub fn vortex(g: &mut G, m: &mut Mem) {
    m.turn += g.dt * (0.6 + g.bass * 2.4);
    let k = g.dt * 60.0;
    g.echo(1.0 - (0.014 + g.bass * 0.012) * k, (0.035 + g.bass * 0.05) * k, 0.95);
    let arms = 5;
    let l = inks(g, 0.1, 1.0);
    for s in 0..arms {
        let base = m.turn + s as f32 / arms as f32 * TAU;
        let pts: Vec<(f32, f32)> = (0..40).map(|i| {
            let f = i as f32 / 39.0;
            let r = g.m * (0.14 + f * 0.52);
            let a = base + f * 1.7 + g.wav(f) * 0.16;
            (g.cx + cos(a) * r, g.cy + sin(a) * r)
        }).collect();
        let e: Vec<f32> = (0..=20).map(|i| g.band(i as f32 / 20.0 * 0.85)).collect();
        g.trace(&pts, false, 1.1 * g.u, |t| dim(ink(&l, t), (0.05 + e[(t * 20.0) as usize] * 0.40) * (1.0 - t * 0.5)));
    }
    let (c, k) = (g.pal(0.9), g.bass);
    g.glow(g.cx, g.cy, g.m * 0.10, BLACK, 0.0);
    g.ring(g.cx, g.cy, g.m * (0.055 + k * 0.03), 0.8 * g.u, c, 0.25 + k * 0.5);
}

pub fn mirror(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    if m.a.len() != 65 * 3 { m.a = vec![0.0; 65 * 3]; }
    let (n, half) = (64, g.fh * 0.42);
    // три слоя: задние отстают и расплываются
    for (k, lag) in [22.0f32, 7.0, 3.2].into_iter().enumerate() {
        for i in 0..=n {
            let u = i as f32 / n as f32;
            let v = (g.band(0.02 + u * 0.82) * 2.0 + g.band(u * 0.82) + g.band(0.05 + u * 0.82)) * 0.25 * (1.0 - u * 0.25);
            let q = &mut m.a[k * 65 + i];
            *q += (v * (1.0 + k as f32 * 0.14) - *q) * (1.0 - (-g.dt * lag).exp());
        }
    }
    let at = |m: &Mem, k: usize, x: f32| {
        let f = ((x / g.fw - 0.5).abs() * 2.0).min(1.0) * 63.99;
        let i = f as usize;
        let s = step(0.0, 1.0, f - i as f32);
        m.a[k * 65 + i] * (1.0 - s) + m.a[k * 65 + i + 1] * s
    };
    let curves: Vec<Vec<f32>> = (0..3).map(|k| (0..g.w).map(|x| at(m, k, x as f32) * half + g.u).collect()).collect();
    let l = inks(g, 0.08, 1.0);
    for (k, a) in [(2usize, 0.16f32), (1, 0.26), (0, 0.90)] {
        for y in 0..g.h {
            let e = (y as f32 + 0.5 - g.cy).abs();
            for x in 0..g.w {
                let v = (curves[k][x] - e + 0.5).clamp(0.0, 1.0);
                if v <= 0.0 { continue; }
                let (d, side) = (e / half, (x as f32 / g.fw - 0.5).abs());
                let c = ink(&l, 0.10 + d * 0.75 + side * 0.3);
                let rim = if k == 0 { step(5.0 * g.u, 0.0, curves[k][x] - e) * 0.55 } else { 0.0 };
                g.lit(y * g.w + x, c, v * a * (0.38 + d * 0.45 + rim));
            }
        }
    }
    for s in [1.0, -1.0] {
        let pts: Vec<(f32, f32)> = (0..=g.w / 3).map(|i| { let x = (i * 3).min(g.w - 1); (x as f32, g.cy + s * curves[0][x]) }).collect();
        g.trace(&pts, false, 0.7 * g.u, |t| dim(mix(ink(&l, 0.75 + (t - 0.5).abs() * 0.5), WHITE, 0.45), 0.8));
    }
    let c = g.pal(0.95);
    g.slab(0.0, g.cy - 0.5 * g.u, g.fw, g.cy + 0.5 * g.u, 0.0, 0.30, false, |x, _| dim(c, 1.0 - x * x));
}

pub fn neon(g: &mut G, m: &mut Mem) {
    g.fade(0.30);
    m.turn += g.dt * (0.7 + g.level * 1.6);
    let parts = [g.group(0.0, 0.12), g.group(0.12, 0.35), g.group(0.35, 0.6), g.group(0.6, 1.0)];
    for (k, v) in parts.into_iter().enumerate() {
        let f = k as f32;
        let amp = v * g.fh * 0.40 + g.fh * 0.02;
        let c = g.pal(0.08 + f * 0.30);
        let (fw, cy, turn) = (g.fw, g.cy, m.turn);
        let line = |shift: f32, amp: f32| -> Vec<(f32, f32)> {
            (0..=120).map(|i| {
                let u = i as f32 / 120.0;
                let env = sin(PI * u).max(0.0).powf(1.2);
                let y = sin(u * TAU * (1.1 + f * 0.8) + turn * (1.0 + f * 0.35) + f + shift) + 0.35 * sin(u * TAU * (2.7 + f) - turn * 1.7 + shift * 2.0);
                (u * fw, cy + y * amp * env * 0.8)
            }).collect()
        };
        for s in 1..6 {
            let pts = line(s as f32 * 0.17, amp * (1.0 - s as f32 * 0.13));
            g.trace(&pts, false, 0.4 * g.u, |t| dim(c, (0.30 - s as f32 * 0.045) * sin(t * PI)));
        }
        let pts = line(0.0, amp);
        g.neon(&pts, false, 1.0 * g.u, 0.45 + v * 0.65, |_| c);
        let at = ((g.t * (0.11 + f * 0.04) + f * 0.23).fract() * 120.0) as usize;
        g.star(pts[at].0, pts[at].1, (1.0 + v * 1.6) * g.u, c, 0.6 + v * 0.6);
    }
}

pub fn voice(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    m.turn += g.dt * (1.3 + g.level * 2.6);
    let n = 7;
    for k in 0..n {
        let f = k as f32;
        let u = f / (n - 1) as f32;
        let v = g.group(u * 0.7, u * 0.7 + 0.14);
        let amp = (0.03 + v * 0.42 + g.level * 0.06) * g.fh * (1.0 - (u - 0.4).abs() * 0.4);
        let c = g.pal(0.06 + u * 0.9);
        let top: Vec<f32> = (0..g.w).map(|x| {
            let q = x as f32 / g.fw;
            let env = (1.0 / (1.0 + ((q - 0.5 - 0.10 * sin(m.turn * 0.3 + f * 2.0)) * 5.2).powi(4))).powi(2) * sin(PI * q);
            let s = sin(q * (7.0 + f * 1.3) + m.turn * (0.8 + f * 0.12) * if k & 1 == 0 { 1.0 } else { -1.0 } + f * 1.9);
            s * amp * env
        }).collect();
        // заливка до средней линии, прозрачнее к ней
        for x in 0..g.w {
            let h = top[x];
            let (a, b) = if h < 0.0 { (g.cy + h, g.cy) } else { (g.cy, g.cy + h) };
            for y in a.max(0.0) as usize..(b.max(0.0) as usize + 1).min(g.h) {
                let d = ((y as f32 + 0.5 - g.cy) / h.abs().max(1.0)).abs();
                if d <= 1.0 { g.lit(y * g.w + x, c, 0.09 + d * d * 0.30); }
            }
        }
        let pts: Vec<(f32, f32)> = (0..=g.w / 3).map(|i| { let x = (i * 3).min(g.w - 1); (x as f32, g.cy + top[x]) }).collect();
        g.trace(&pts, false, 0.65 * g.u, |t| dim(mix(c, WHITE, 0.35), 0.85 * sin(t * PI)));
    }
    let c = g.pal(0.8);
    g.slab(0.0, g.cy - 0.4 * g.u, g.fw, g.cy + 0.4 * g.u, 0.0, 0.5, false, |x, _| dim(c, (1.0 - x * x) * 0.8));
}

/// Дорожка громкости, как в аудиоредакторе: прошлое слева, сейчас — у головки.
pub fn waveform(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let pitch = (4.2 * g.u / g.dens.sqrt()).max(2.0);
    let n = (g.fw * 0.72 / pitch) as usize;
    m.clock += g.dt * 26.0;
    m.turn = m.turn.max(g.level * 0.55 + g.bass * 0.5);
    while m.clock >= 1.0 {
        m.clock -= 1.0;
        let hi = g.high;
        m.a.push(m.turn.min(1.0));
        m.b.push(hi);
        m.turn = 0.0;
        if m.a.len() > n { m.a.remove(0); m.b.remove(0); }
    }
    let head = g.fw * 0.72;
    let half = g.fh * 0.44;
    let len = m.a.len();
    for i in 0..len {
        let x = head - (len - i) as f32 * pitch - m.clock * pitch;
        let (v, hi) = (m.a[i], m.b[i]);
        let old = (x / head).clamp(0.0, 1.0);
        let (c0, c1) = (g.pal(0.15 + old * 0.3), g.pal(0.45 + old * 0.5));
        let h = (v * half).max(0.8 * g.u);
        g.slab(x - pitch * 0.34, g.cy - h, x + pitch * 0.34, g.cy + h * 0.72, pitch * 0.34, 0.35 + old * 0.65, true, |_, y| mix(c0, c1, (y * 2.0 - 1.0).abs()));
        g.slab(x - pitch * 0.34, g.cy - h * hi, x + pitch * 0.34, g.cy + h * hi * 0.72, pitch * 0.34, 0.5, false, |_, _| c1);
    }
    // впереди — живая форма звука
    let l = inks(g, 0.5, 1.0);
    let pts: Vec<(f32, f32)> = (0..=60).map(|i| { let u = i as f32 / 60.0; (head + u * (g.fw - head), g.cy + g.wav(u) * half * 0.5 * (1.0 - u)) }).collect();
    g.trace(&pts, false, 0.7 * g.u, |t| dim(ink(&l, t), 0.9 * (1.0 - t)));
    let c = g.pal(0.95);
    g.line(head, g.fh * 0.04, head, g.fh * 0.96, 0.6 * g.u, c, 0.8);
    g.star(head, g.fh * 0.04, 2.0 * g.u, c, 0.8 + g.kick * 0.5);
    for i in 0..=((g.fw / (pitch * 10.0)) as usize) {
        let x = head - m.clock * pitch - (i as f32 * 10.0 - 40.0) * pitch;
        g.line(x, g.fh - 4.0 * g.u, x, g.fh - 1.0, 0.3 * g.u, c, 0.35);
    }
}

pub fn rings(g: &mut G, m: &mut Mem) {
    g.fade(0.42);
    m.turn += g.dt * (0.12 + g.mid * 0.5);
    let l = inks(g, 0.05, 1.0);
    for k in 0..5 {
        let f = k as f32;
        let r = g.m * (0.14 + f * 0.062) * (1.0 + g.bass * 0.10);
        let v = g.group(f * 0.18, f * 0.18 + 0.16);
        let dir = if k & 1 == 0 { 1.0 } else { -1.0 };
        let pts = g.loop_of(200, m.turn * dir * (1.0 + f * 0.2) + f, |q| {
            let e = (q * 2.0 - 1.0).abs();
            r + g.wav((e * 0.5 + f * 0.1).fract()) * g.m * (0.018 + v * 0.055) + g.band(e * 0.9) * g.m * 0.035
        });
        let a = 0.28 + v * 0.75;
        g.trace(&pts, true, 2.4 * g.u, |t| dim(ink(&l, f / 5.0 + (t * 2.0 - 1.0).abs() * 0.25), a * 0.14));
        g.trace(&pts, true, 0.75 * g.u, |t| dim(ink(&l, f / 5.0 + (t * 2.0 - 1.0).abs() * 0.25), a));
    }
    let c = g.pal(0.6);
    g.glow(g.cx, g.cy, g.m * 0.13, c, g.bass * 0.7 + g.kick * 0.2);
}

/// Хребты спектра, каждый ближний закрывает дальний.
pub fn ridges(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(26.0, 12, 46);
    m.clock += g.dt * 13.0;
    while m.clock >= 1.0 { m.clock -= 1.0; m.hist.push_front(g.now()); }
    m.hist.truncate(n + 1);
    let (x0, x1) = (g.fw * 0.14, g.fw * 0.86);
    let gap = g.fh * 0.74 / n as f32;
    for k in (0..n).rev() {
        let row = m.hist.get(k).copied().unwrap_or([0.0; 64]);
        let base = g.fh * 0.95 - (k as f32 + m.clock) * gap;
        let near = 1.0 - k as f32 / n as f32;
        let tall = g.fh * 0.30 * (0.5 + 0.5 * near);
        let top: Vec<f32> = (0..g.w).map(|x| {
            let u = (x as f32 - x0) / (x1 - x0);
            if !(0.0..=1.0).contains(&u) { return base; }
            let e = (u * 2.0 - 1.0).abs();
            let env = (1.0 - e * e).powi(2);
            let grit = (noise(u * 42.0, k as f32 * 3.7 + 0.5) - 0.5) * 0.05;
            base - (G::was(&row, e * 0.75) * env * (0.75 + noise(u * 19.0, k as f32) * 0.5) + grit * env) * tall
        }).collect();
        g.under(&top, base + gap * 0.4, true, |_, d| (BLACK, if d < 0.0 { 0.0 } else { 0.96 }));
        let pts: Vec<(f32, f32)> = (0..=g.w / 2).map(|i| { let x = (i * 2).min(g.w - 1); (x as f32, top[x]) }).filter(|p| p.0 >= x0 && p.0 <= x1).collect();
        let c = g.pal(0.25 + near * 0.7);
        g.trace(&pts, false, 0.65 * g.u, |t| dim(c, (0.30 + near * 0.75) * step(0.0, 0.06, t) * step(1.0, 0.94, t)));
    }
}

pub fn lines(g: &mut G, m: &mut Mem) {
    g.fade(0.20);
    m.turn += g.dt * (0.35 + g.level * 0.9);
    let n = g.many(30.0, 14, 60);
    let l = inks(g, 0.05, 1.0);
    let b: Vec<f32> = (0..=40).map(|i| g.band(i as f32 / 40.0 * 0.85)).collect();
    for k in 0..n {
        let f = k as f32 / (n - 1) as f32;
        let pts: Vec<(f32, f32)> = (0..=70).map(|i| {
            let u = i as f32 / 70.0;
            let v = b[((u * 40.0) as usize).min(40)];
            let y = 0.5 + (f - 0.5) * (0.62 + 0.34 * sin(u * 3.0 + m.turn))
                + 0.085 * sin(u * 5.0 + m.turn * 1.3 + f * 2.2) + 0.045 * sin(u * 11.0 - m.turn * 1.9 + f * 4.0)
                + v * 0.22 * sin(f * PI * 2.0 + u * 6.0 + m.turn);
            (u * g.fw, y * g.fh)
        }).collect();
        let hot = g.band(f * 0.9);
        g.trace(&pts, false, (0.35 + hot * 0.6) * g.u, |t| dim(ink(&l, f * 0.6 + t * 0.4), (0.22 + hot * 0.7) * (0.35 + 0.65 * sin(t * PI))));
        if k % 4 == 0 {
            let p = pts[((g.t * (0.05 + f * 0.05) + f * 7.3).fract() * 70.0) as usize];
            g.star(p.0, p.1, (0.7 + hot) * g.u, l[(f * 64.0) as usize], 0.5 + hot * 0.6);
        }
    }
}

pub fn lissajous(g: &mut G, m: &mut Mem) {
    g.fade(0.62);
    m.turn += g.dt * (0.25 + g.mid * 0.5);
    let (c, r) = (g.pal(0.5), g.m * 0.45);
    if m.n % 3 == 0 {
        g.ring(g.cx, g.cy, r, 0.3 * g.u, c, 0.09);
        g.ring(g.cx, g.cy, r * 0.5, 0.3 * g.u, c, 0.06);
        for k in 0..12 { let a = k as f32 / 12.0 * TAU; g.line(g.cx + a.cos() * r * 0.94, g.cy + a.sin() * r * 0.94, g.cx + a.cos() * r, g.cy + a.sin() * r, 0.3 * g.u, c, 0.12); }
    }
    m.n += 1;
    let l = inks(g, 0.15, 1.0);
    let (ca, sa) = (m.turn.cos(), m.turn.sin());
    let shift = 0.13 + 0.05 * sin(g.t * 0.3);
    let pts: Vec<(f32, f32)> = (0..220).map(|i| {
        let u = i as f32 / 220.0 * (1.0 - shift);
        let (x, y) = (g.wav(u), g.wav(u + shift));
        let (x, y) = (x * ca - y * sa, x * sa + y * ca);
        (g.cx + x * r * 1.05, g.cy + y * r * 1.05)
    }).collect();
    let k = 0.30 + g.level * 0.4;
    g.trace(&pts, false, 2.2 * g.u, |t| dim(ink(&l, t), k * 0.16));
    g.trace(&pts, false, 0.65 * g.u, |t| dim(ink(&l, t), k * (0.4 + 0.6 * t)));
    let p = pts[219];
    g.star(p.0, p.1, 1.6 * g.u, WHITE, 0.6);
}

pub fn ecg(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let c = if g.own { hex(0x3CFF9A) } else { g.pal(0.65) };
    let cell = g.fh / 10.0;
    for i in 0..=(g.fw / cell * 2.0) as i32 { let x = i as f32 * cell * 0.5; g.line(x, 0.0, x, g.fh, 0.3 * g.u, c, if i % 2 == 0 { 0.10 } else { 0.04 }); }
    for i in 0..=20 { let y = i as f32 * cell * 0.5; g.line(0.0, y, g.fw, y, 0.3 * g.u, c, if i % 2 == 0 { 0.10 } else { 0.04 }); }
    let n = 420usize;
    if m.a.len() != n { m.a = vec![0.0; n]; m.clock = 9.0; }
    if g.beat { m.clock = 0.0; m.b = vec![0.55 + g.bass * 0.6]; }
    let speed = n as f32 / 4.2;
    let from = m.turn;
    m.turn += g.dt * speed;
    // зубцы P-QRS-T
    let bump = |t: f32, at: f32, w: f32, h: f32| h * (-((t - at) / w).powi(2)).exp();
    let steps = (m.turn as i64 - from as i64).clamp(0, 200);
    for s in 0..steps {
        let t = m.clock + s as f32 / speed;
        let k = m.b.first().copied().unwrap_or(0.0);
        let y = bump(t, 0.05, 0.018, -0.14) + bump(t, 0.085, 0.013, 1.0) + bump(t, 0.12, 0.016, -0.30) + bump(t, 0.29, 0.045, 0.22);
        let hum = g.wav((s as f32 * 0.037 + g.t).fract()) * 0.035 * g.level;
        let i = ((from as i64 + s) % n as i64) as usize;
        m.a[i] = y * k + hum;
    }
    m.clock += g.dt;
    let head = m.turn as usize % n;
    let (fw, fh) = (g.fw, g.fh);
    let pts = |a: usize, b: usize| -> Vec<(f32, f32)> { (a..b).map(|i| (i as f32 / (n - 1) as f32 * fw, fh * 0.56 - m.a[i] * fh * 0.42)).collect() };
    let (new, old) = (pts(0, head + 1), pts((head + 18).min(n), n));
    let age = |i: f32| { let d = (head as f32 - i).rem_euclid(n as f32) / n as f32; (1.0 - d).powf(1.6) };
    for (p, a, len) in [(&new, 0.0, head as f32), (&old, (head + 18) as f32, (n as f32 - head as f32 - 18.0).max(0.0))] {
        if p.len() < 2 { continue; }
        g.trace(p, false, 3.0 * g.u, |t| dim(c, 0.12 * age(a + t * len)));
        g.trace(p, false, 0.9 * g.u, |t| dim(mix(c, WHITE, 0.25), 0.12 + 0.9 * age(a + t * len)));
    }
    if let Some(p) = new.last() { g.star(p.0, p.1, 2.4 * g.u, c, 1.1); }
    // сердце бьётся вместе с музыкой
    let s = g.m * 0.050 * (1.0 + g.kick * 0.35);
    let (hx, hy) = (g.fw - g.m * 0.12, g.m * 0.11);
    let heart: Vec<(f32, f32)> = (0..48).map(|i| {
        let a = i as f32 / 48.0 * TAU;
        (hx + 16.0 * a.sin().powi(3) * s / 16.0, hy - (13.0 * a.cos() - 5.0 * (2.0 * a).cos() - 2.0 * (3.0 * a).cos() - (4.0 * a).cos()) * s / 16.0)
    }).collect();
    let red = if g.own { hex(0xFF4060) } else { g.pal(0.9) };
    g.poly(&heart, 0.55 + g.kick * 0.5, false, |_, _| red);
    g.glow(hx, hy, s * 3.0, red, 0.15 + g.kick * 0.5);
}

pub fn circle_scope(g: &mut G, m: &mut Mem) {
    let k = g.dt * 60.0;
    g.echo(1.0 + 0.010 * k * (0.4 + g.bass * 2.0), 0.004 * k, 0.86);
    m.turn += g.dt * 0.2;
    let l = inks(g, 0.1, 1.0);
    let r0 = g.m * (0.24 + g.bass * 0.05);
    for (s, a) in [(1.0f32, 0.55f32), (-1.0, 0.30)] {
        let pts = g.loop_of(260, m.turn, |f| {
            let e = (f * 2.0 - 1.0).abs();
            r0 + s * g.wav(e) * g.m * 0.15 + g.band(e * 0.7) * g.m * 0.03
        });
        let k = a * (0.5 + g.level * 0.6);
        g.trace(&pts, true, 2.6 * g.u, |t| dim(ink(&l, (t * 2.0 - 1.0).abs()), k * 0.14));
        g.trace(&pts, true, 0.7 * g.u, |t| dim(ink(&l, (t * 2.0 - 1.0).abs()), k));
    }
    let c = g.pal(0.8);
    g.ring(g.cx, g.cy, r0 * 0.52, 0.4 * g.u, c, 0.05 + g.kick * 0.25);
}

/// Струны: каждая звучит своей частотой, удар — щипок.
pub fn strings(g: &mut G, m: &mut Mem) {
    g.fade(0.0);
    let n = g.many(11.0, 6, 22);
    if m.a.len() != n { (m.a, m.b) = (vec![0.0; n], vec![0.0; n]); }
    let (x0, x1) = (g.fw * 0.05, g.fw * 0.95);
    let c = g.pal(0.5);
    // лады и метки
    for k in 0..9 {
        let x = x0 + (x1 - x0) * (1.0 - 0.80f32.powi(k)) / 0.866;
        g.slab(x - 0.7 * g.u, g.fh * 0.05, x + 0.7 * g.u, g.fh * 0.95, 0.5 * g.u, 0.16, false, |q, _| dim(c, 1.1 - q * 0.6));
        if matches!(k, 2 | 4 | 6) { g.disc(x + 9.0 * g.u, g.cy, 2.6 * g.u, c, 0.14); }
    }
    for i in 0..n {
        let u = (i as f32 + 0.5) / n as f32;
        let v = g.band((1.0 - u) * 0.86);
        m.b[i] += g.dt * (9.0 + (1.0 - u) * 26.0);
        m.a[i] = (m.a[i] * (-g.dt * 3.4).exp()).max(v);
        let (amp, ph) = (m.a[i], m.b[i]);
        let y = g.fh * (0.08 + 0.84 * u);
        let col = g.pal(0.08 + (1.0 - u) * 0.9);
        let thick = (0.45 + u * 1.1) * g.u;
        let swing = amp * g.fh / n as f32 * 0.95;
        let bend = |q: f32, s: f32| {
            let mode = 1.0 + (i % 3) as f32;
            (sin(q * PI * mode) * 0.65 + sin(q * PI) * 0.45 + 0.20 * sin(q * PI * (mode + 2.0) + ph)) * s
        };
        // размытая середина: струна видна сразу в нескольких положениях
        if swing > 0.8 {
            for k in 0..7 {
                let s = swing * (k as f32 / 3.0 - 1.0);
                let pts: Vec<(f32, f32)> = (0..=48).map(|j| { let q = j as f32 / 48.0; (x0 + (x1 - x0) * q, y + bend(q, s)) }).collect();
                g.trace(&pts, false, thick * 0.6, |_| dim(col, 0.10 + amp * 0.10));
            }
        }
        let s = swing * sin(ph * 3.0);
        let pts: Vec<(f32, f32)> = (0..=60).map(|j| { let q = j as f32 / 60.0; (x0 + (x1 - x0) * q, y + bend(q, s)) }).collect();
        let now = g.t * 2.0;
        g.trace(&pts, false, thick, |t| dim(mix(col, WHITE, 0.25 + 0.3 * sin(t * 40.0 + now).max(0.0)), 0.42 + amp * 0.8));
        for x in [x0, x1] { g.plate(x, y, thick + 1.6 * g.u, dim(col, 0.45), 1.0); g.disc(x - 0.5 * g.u, y - 0.5 * g.u, 0.8 * g.u, WHITE, 0.6); }
    }
}
