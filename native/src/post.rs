//! Обработка готового кадра визуализатора: зеркало, свечение, вспышка на удар, развёртка, фон и виньетка.


/// Умножить все четыре канала на k/256 — по два канала за одно умножение.
#[inline(always)]
fn dim(p: u32, k: u32) -> u32 {
    ((p & 0x00FF_00FF) * k >> 8 & 0x00FF_00FF) | ((p >> 8 & 0x00FF_00FF) * k & 0xFF00_FF00)
}
use std::cell::RefCell;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Post {
    /// Сила свечения ×256; 0 — выключено.
    pub glow: i32,
    pub mirror: i32,
    /// Сколько прибавить к каждому каналу на удар; 0 — нет вспышки.
    pub flash: i32,
    pub scan: i32,
    /// 0 — прозрачный фон, 1 — ровный, 2 — с виньеткой.
    pub back: i32,
    /// 0xRRGGBB.
    pub color: u32,
}

/// Прибавить свет: каналы не выше 255, прозрачность — не меньше самого яркого канала.
#[inline(always)]
fn add(p: u32, r: i32, g: i32, b: i32) -> u32 {
    let r = ((p >> 16 & 255) as i32 + r).min(255);
    let g = ((p >> 8 & 255) as i32 + g).min(255);
    let b = ((p & 255) as i32 + b).min(255);
    let a = ((p >> 24) as i32).max(r).max(g).max(b);
    (a << 24 | r << 16 | g << 8 | b) as u32
}

#[derive(Default)]
struct Work {
    light: [Vec<i32>; 3],
    tmp: Vec<i32>,
}

thread_local! {
    // рабочие буферы живут между кадрами: выделять их 60 раз в секунду незачем
    static WORK: RefCell<Work> = RefCell::default();
}

/// Размытие 5×5, дважды — выходит почти гауссово.
#[inline(always)]
fn blur(a: &mut [i32], t: &mut [i32], w: usize, h: usize) {
    for _ in 0..2 {
        for (src, dst) in a.chunks_exact(w).zip(t.chunks_exact_mut(w)) {
            for x in (0..w.min(2)).chain(w.saturating_sub(2).max(2)..w) {
                let part = &src[x.saturating_sub(2)..(x + 3).min(w)];
                dst[x] = part.iter().sum::<i32>() / part.len() as i32;
            }
            if w > 4 {
                for (d, s) in dst[2..].iter_mut().zip(src.windows(5)) {
                    *d = (s[0] + s[1] + s[2] + s[3] + s[4]) / 5;
                }
            }
        }
        for (y, dst) in a.chunks_exact_mut(w).enumerate() {
            let (y0, y1) = (y.saturating_sub(2), (y + 3).min(h));
            dst.copy_from_slice(&t[y0 * w..y0 * w + w]);
            for r in y0 + 1..y1 {
                for (d, s) in dst.iter_mut().zip(&t[r * w..r * w + w]) {
                    *d += s;
                }
            }
            match (y1 - y0) as i32 {
                5 => dst.iter_mut().for_each(|d| *d /= 5),
                n => dst.iter_mut().for_each(|d| *d /= n),
            }
        }
    }
}

/// Картинка в 4 раза меньше, размытая, прибавляется светом. Светится только яркое.
#[inline(always)]
fn bloom(out: &mut [u32], w: usize, h: usize, k: i32) {
    let (bw, bh) = (w.div_ceil(4), h.div_ceil(4));
    WORK.with_borrow_mut(|work| {
        let Work { light, tmp } = work;
        tmp.resize(bw * bh, 0);
        for l in light.iter_mut() {
            l.resize(bw * bh, 0);
        }
        for by in 0..bh {
            for bx in 0..bw {
                let (mut s, mut n) = ([0i32; 3], 0);
                for yy in (by * 4..(by * 4 + 4).min(h)).step_by(2) {
                    for xx in (bx * 4..(bx * 4 + 4).min(w)).step_by(2) {
                        let p = out[yy * w + xx];
                        s[0] += (p >> 16 & 255) as i32;
                        s[1] += (p >> 8 & 255) as i32;
                        s[2] += (p & 255) as i32;
                        n += 1;
                    }
                }
                for (l, s) in light.iter_mut().zip(s) {
                    l[by * bw + bx] = (s / n.max(1) - 40).max(0);
                }
            }
        }
        for l in light.iter_mut() {
            blur(l, tmp, bw, bh);
            l.iter_mut().for_each(|v| *v = *v * k >> 8);
        }
        for (y, row) in out.chunks_exact_mut(w).enumerate() {
            let i = (y / 4) * bw;
            let (r, g, b) = (&light[0][i..i + bw], &light[1][i..i + bw], &light[2][i..i + bw]);
            for (bx, four) in row.chunks_mut(4).enumerate() {
                let (r, g, b) = (r[bx], g[bx], b[bx]);
                if r | g | b != 0 {
                    four.iter_mut().for_each(|p| *p = add(*p, r, g, b));
                }
            }
        }
    });
}

#[inline(always)]
pub fn run(px: &[u32], out: &mut [u32], w: usize, h: usize, p: &Post) {
    if p.mirror != 0 {
        for (src, dst) in px.chunks_exact(w).zip(out.chunks_exact_mut(w)) {
            for (x, d) in dst.iter_mut().enumerate() {
                *d = src[if x < w / 2 { x } else { w - 1 - x }];
            }
        }
    } else {
        out.copy_from_slice(px);
    }
    if p.glow > 0 {
        bloom(out, w, h, p.glow.min(4096));
    }
    if p.flash > 0 {
        let f = p.flash.min(255);
        out.iter_mut().for_each(|v| *v = add(*v, f, f, f));
    }
    if p.scan != 0 {
        for row in out.chunks_exact_mut(w).skip(1).step_by(2) {
            row.iter_mut().for_each(|v| *v = dim(*v, 165));
        }
    }
    if p.back != 0 {
        let (r0, g0, b0) = (p.color >> 16 & 255, p.color >> 8 & 255, p.color & 255);
        let edge = |i: usize, n: usize| {
            let d = (i as f64 - n as f64 / 2.0) / (n as f64 / 2.0);
            (d * d * 128.0) as i32
        };
        let dark = p.back == 2;
        let xs: Vec<i32> = if dark { (0..w).map(|x| edge(x, w)).collect() } else { vec![0; w] };
        for (y, row) in out.chunks_exact_mut(w).enumerate() {
            let vy = if dark { edge(y, h) } else { 0 };
            for (v, &vx) in row.iter_mut().zip(&xs) {
                let q = *v;
                let inv = 255 - (q >> 24);
                let (mut r, mut g, mut b) = ((q >> 16 & 255) + r0 * inv / 255, (q >> 8 & 255) + g0 * inv / 255, (q & 255) + b0 * inv / 255);
                if dark {
                    let keep = 255 - (vx + vy).min(200) as u32;
                    (r, g, b) = (r * keep >> 8, g * keep >> 8, b * keep >> 8);
                }
                *v = 0xFF00_0000 | r.min(255) << 16 | g.min(255) << 8 | b.min(255);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn blur_matches_plain_version() {
        for (w, h) in [(1, 1), (2, 3), (4, 4), (5, 2), (9, 7), (80, 45)] {
            let src: Vec<i32> = (0..w * h).map(|i| (i * 7919 % 256) as i32).collect();
            let (mut a, mut t) = (src.clone(), vec![0; w * h]);
            blur(&mut a, &mut t, w, h);
            let mut b = src;
            for pass in 0..4 {
                let s = b.clone();
                for y in 0..h as i32 {
                    for x in 0..w as i32 {
                        let (mut sum, mut n) = (0, 0);
                        for d in -2..=2 {
                            let (xx, yy) = if pass % 2 == 0 { (x + d, y) } else { (x, y + d) };
                            if (0..w as i32).contains(&xx) && (0..h as i32).contains(&yy) {
                                sum += s[yy as usize * w + xx as usize];
                                n += 1;
                            }
                        }
                        b[y as usize * w + x as usize] = sum / n;
                    }
                }
            }
            assert_eq!(a, b, "{w}x{h}");
        }
    }

    #[test]
    fn odd_sizes_do_not_panic() {
        for (w, h) in [(1, 1), (3, 2), (5, 9), (321, 181)] {
            let px = vec![0x80FF_8040u32; w * h];
            let mut out = vec![0; w * h];
            run(&px, &mut out, w, h, &Post { glow: 300, mirror: 1, flash: 46, scan: 1, back: 2, color: 0x0A0A0F });
            assert!(out.iter().all(|p| p >> 24 == 255));
        }
    }
}
