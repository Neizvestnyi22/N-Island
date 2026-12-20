//! Покадровые проходы визуализатора по всей картинке: след, «эхо», плазма, огонь.

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Plasma {
    pub scale: f64,
    pub time: f64,
    pub cx: f64,
    pub cy: f64,
    pub mid: f64,
    pub alpha: i32,
    pub pad: i32,
}

/// Умножить все четыре канала на k/256 — по два канала за одно умножение.
#[inline(always)]
pub fn dim(p: u32, k: u32) -> u32 {
    ((p & 0x00FF_00FF) * k >> 8 & 0x00FF_00FF) | ((p >> 8 & 0x00FF_00FF) * k & 0xFF00_FF00)
}

/// Цвет 0xRRGGBB с прозрачностью `a` в BGRA с предумножением.
#[inline(always)]
fn pre(c: u32, a: u32) -> u32 {
    a << 24 | ((c >> 16 & 255) * a / 255) << 16 | ((c >> 8 & 255) * a / 255) << 8 | ((c & 255) * a / 255)
}

#[inline(always)]
pub fn fade(px: &mut [u32], keep: u32) {
    if keep == 0 {
        px.fill(0);
    } else {
        for p in px {
            *p = dim(*p, keep);
        }
    }
}

#[inline(always)]
pub fn feedback(src: &[u32], dst: &mut [u32], w: usize, h: usize, (ox, oy): (f64, f64), (cos, sin): (f64, f64), keep: u32) {
    for (y, row) in dst.chunks_exact_mut(w).enumerate() {
        let dy = y as f64 - oy;
        let (bx, by) = (ox - dy * sin, oy + dy * cos);
        for (x, out) in row.iter_mut().enumerate() {
            let dx = x as f64 - ox;
            // отрицательное число после двойного приведения становится огромным и не проходит проверку
            let (sx, sy) = ((bx + dx * cos) as i32 as u32 as usize, (by + dx * sin) as i32 as u32 as usize);
            *out = if sx < w && sy < h { dim(src[sy * w + sx], keep) } else { 0 };
        }
    }
}

/// Синус для чисел до нескольких тысяч; ошибка меньше 0,0003 — на палитре из 256 цветов её не видно.
#[inline(always)]
fn sin(x: f32) -> f32 {
    let t = x * std::f32::consts::FRAC_1_PI;
    let n = (t + if t < 0.0 { -0.5 } else { 0.5 }) as i32; // ближайшее целое число полупериодов
    let r = (t - n as f32) * std::f32::consts::PI;
    let q = r * r;
    let s = r * (1.0 + q * (-0.166_666_55 + q * (0.008_332_2 - q * 0.000_195_2)));
    if n & 1 == 0 { s } else { -s }
}

#[inline(always)]
pub fn plasma(px: &mut [u32], w: usize, h: usize, lut: &[u32], p: &Plasma) {
    use std::f64::consts::TAU;
    let a = p.alpha.clamp(0, 255) as u32;
    let colors: [u32; 256] = std::array::from_fn(|i| pre(lut[i], a));
    let t = p.time;
    // всё, что зависит только от столбца, считаем один раз на кадр:
    // волна по x, синус и косинус наклонной волны, расстояние по x в квадрате
    let cols = w.div_ceil(2);
    let xs: Vec<[f32; 4]> = (0..cols)
        .map(|c| {
            let fx = (c * 2) as f64 * p.scale;
            let (s, k) = (fx * 0.7).sin_cos();
            [(fx + t).sin() as f32, s as f32, k as f32, ((fx - p.cx) * (fx - p.cx)) as f32]
        })
        .collect();
    let shift = (t * 1.7 % TAU) as f32;
    let base = p.mid * 0.7 + t * 0.03;
    let base = (base - base.floor()) as f32;
    let mut line = vec![0u32; cols];
    for y in (0..h).step_by(2) {
        let fy = y as f64 * p.scale;
        let wy = (fy * 1.3 - t * 1.1).sin() as f32;
        let (s2, c2) = (fy * 0.7 + t * 0.6).sin_cos();
        let (s2, c2) = (s2 as f32, c2 as f32);
        let dy = ((fy - p.cy) * (fy - p.cy)) as f32;
        for (out, &[sx, s1, c1, dx]) in line.iter_mut().zip(&xs) {
            let v = sx + wy + s1 * c2 + c1 * s2 + sin((dx + dy).sqrt() * 1.4 - shift);
            let mut u = (v + 4.0) * 0.125 + base; // всегда ≥ 0
            u -= u as i32 as f32;
            let u = if u < 0.5 { u * 2.0 } else { 2.0 - u * 2.0 }; // туда-обратно по палитре — без резкой границы
            *out = colors[(u * 255.0) as i32 as usize & 255];
        }
        let end = (y + 2).min(h) * w;
        for row in px[y * w..end].chunks_exact_mut(w) {
            for (pair, &c) in row.chunks_mut(2).zip(&line) {
                pair.fill(c);
            }
        }
    }
}

#[inline(always)]
fn noise(x: i32, y: i32) -> f32 {
    let h = x.wrapping_mul(374_761_393).wrapping_add(y.wrapping_mul(668_265_263));
    let h = (h ^ (h >> 13)).wrapping_mul(1_274_126_177);
    ((h ^ (h >> 16)) & 0xFFFF) as f32 / 65535.0
}

fn mix(a: u32, b: u32, t: f64) -> u32 {
    let t = t.clamp(0.0, 1.0);
    let one = |s: u32| {
        let (x, y) = ((a >> s & 255) as f64, (b >> s & 255) as f64);
        ((x + (y - x) * t) as u32) << s
    };
    one(16) | one(8) | one(0)
}

fn flame(v: f64) -> u32 {
    if v < 0.3 {
        mix(0x400000, 0xD02000, v / 0.3)
    } else if v < 0.65 {
        mix(0xD02000, 0xFF9A10, (v - 0.3) / 0.35)
    } else {
        mix(0xFF9A10, 0xFFFFD0, (v - 0.65) / 0.35)
    }
}

/// Один шаг огня. Две нижние строки `heat` уже заполнены звуком.
#[inline(always)]
pub fn fire(heat: &mut [f32], px: &mut [u32], w: usize, h: usize, lut: &[u32], art: bool, frame: i32) {
    let cool = 0.9 / h as f32 + 0.004;
    let seed = frame.wrapping_mul(3);
    for y in 0..h - 2 {
        let (up, below) = heat[y * w..].split_at_mut(w);
        let (r1, rest) = below.split_at(w);
        let r2 = &rest[..w];
        for x in 0..w {
            let (l, r) = (x.saturating_sub(1), (x + 1).min(w - 1));
            let s = r1[l] + r1[x] + r1[r] + r2[x];
            let c = cool * (0.5 + noise(seed.wrapping_add(x as i32), y as i32));
            up[x] = (s / 4.03 - c).max(0.0);
        }
    }
    // готовые цвета на 1024 ступени жара вместо расчёта градиента в каждом пикселе
    const STEPS: usize = 1024;
    let table: Vec<u32> = (0..=STEPS)
        .map(|i| {
            let v = i as f64 / STEPS as f64;
            let c = if art { flame(v) } else { lut[(v * 255.0) as usize] };
            pre(c, (v * 420.0).min(255.0) as u32)
        })
        .collect();
    for (p, &v) in px.iter_mut().zip(heat.iter()) {
        *p = if v < 0.01 { 0 } else { table[(v.min(1.0) * STEPS as f32) as usize] };
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dim_matches_per_channel() {
        for p in [0u32, 0xFFFF_FFFF, 0x1234_5678, 0x80FF_0001] {
            for k in [0u32, 1, 105, 160, 252, 255] {
                let one = |s: u32| ((p >> s & 255) * k >> 8) << s;
                assert_eq!(dim(p, k), one(24) | one(16) | one(8) | one(0));
            }
        }
    }

    #[test]
    fn sine_is_close() {
        let mut x = -300.0f32;
        while x < 300.0 {
            assert!((sin(x) - (x as f64).sin() as f32).abs() < 3e-4, "{x}");
            x += 0.037;
        }
    }

    #[test]
    fn odd_sizes_do_not_panic() {
        let lut = [0xFF_FFFFu32; 256];
        for (w, h) in [(1, 3), (3, 3), (7, 5), (320, 181)] {
            let mut px = vec![0u32; w * h];
            plasma(&mut px, w, h, &lut, &Plasma { scale: 0.04, time: 12345.6, cx: 3.0, cy: 2.0, mid: 0.4, alpha: 300, pad: 0 });
            assert!(px.iter().all(|&p| p == 0xFFFF_FFFF));
            let mut heat = vec![0.7f32; w * h];
            fire(&mut heat, &mut px, w, h, &lut, true, i32::MAX);
            let src = px.clone();
            feedback(&src, &mut px, w, h, (w as f64 / 2.0, h as f64 / 2.0), (0.97, 0.05), 238);
        }
    }
}
