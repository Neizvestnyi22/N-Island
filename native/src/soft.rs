//! Мягкие картинки: размытие обложки и обоев, тающие края рисунка в плеере.

/// Размытие средним по соседям: скользящая сумма, поэтому радиус на скорость не влияет. Точки — 0x00RRGGBB.
pub fn blur(px: &mut [u32], w: usize, h: usize, r: usize, passes: usize) {
    let mut tmp = vec![0u32; px.len()];
    for _ in 0..passes {
        for y in 0..h { line(px, &mut tmp, y * w, 1, w, r); }
        for x in 0..w { line(&tmp, px, x, w, h, r); }
    }
}

fn line(from: &[u32], to: &mut [u32], start: usize, step: usize, len: usize, r: usize) {
    let at = |i: isize| from[start + i.clamp(0, len as isize - 1) as usize * step];
    let n = 2 * r as u32 + 1;
    let (mut a, mut b, mut c) = (0u32, 0u32, 0u32);
    for i in -(r as isize)..=r as isize {
        let p = at(i);
        a += p >> 16 & 255; b += p >> 8 & 255; c += p & 255;
    }
    for i in 0..len as isize {
        to[start + i as usize * step] = (a / n) << 16 | (b / n) << 8 | c / n;
        let (new, old) = (at(i + r as isize + 1), at(i - r as isize));
        a = a + (new >> 16 & 255) - (old >> 16 & 255);
        b = b + (new >> 8 & 255) - (old >> 8 & 255);
        c = c + (new & 255) - (old & 255);
    }
}

/// Цвет насыщеннее: под тёмным стеклом обычный цвет обоев выглядел бы серым.
pub fn vivid(px: &mut [u32], k: f64) {
    for p in px {
        let (r, g, b) = ((*p >> 16 & 255) as f64, (*p >> 8 & 255) as f64, (*p & 255) as f64);
        let l = r * 0.3 + g * 0.59 + b * 0.11;
        let v = |x: f64| (l + (x - l) * k).clamp(0.0, 255.0) as u32;
        *p = v(r) << 16 | v(g) << 8 | v(b);
    }
}

/// Края рисунка тают (edge), под ним — мягкое пятно фона (pool) густотой thick. Цвета умножены на прозрачность.
pub fn melt(src: &[u32], out: &mut [u32], edge: &[u8], pool: &[u8], back: u32, thick: u32) {
    let (br, bg, bb) = (back >> 16 & 255, back >> 8 & 255, back & 255);
    for (((o, &p), &e), &q) in out.iter_mut().zip(src).zip(edge).zip(pool) {
        let e = e as u32;
        let (a, r, g, b) = ((p >> 24) * e / 255, (p >> 16 & 255) * e / 255, (p >> 8 & 255) * e / 255, (p & 255) * e / 255);
        let k = q as u32 * thick / 255 * (255 - a) / 255;
        *o = (a + k).min(255) << 24 | (r + br * k / 255).min(255) << 16 | (g + bg * k / 255).min(255) << 8 | (b + bb * k / 255).min(255);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn flat_stays_flat_and_dot_spreads() {
        let mut a = vec![0x336699u32; 30 * 20];
        blur(&mut a, 30, 20, 3, 3);
        assert!(a.iter().all(|&p| p == 0x336699));
        let mut b = vec![0u32; 31 * 21];
        b[10 * 31 + 15] = 0xffffff;
        blur(&mut b, 31, 21, 2, 1);
        assert!(b[10 * 31 + 15] > 0 && b[8 * 31 + 13] > 0 && b[0] == 0);
        let mut c = vec![0x102030u32; 2]; // радиус больше картинки
        blur(&mut c, 2, 1, 9, 2);
        assert_eq!(c[0], 0x102030);
    }

    #[test]
    fn edges_melt() {
        let (src, mut out) = ([0xffffffffu32; 2], [0u32; 2]);
        melt(&src, &mut out, &[255, 0], &[255, 255], 0x0a0a0f, 0);
        assert_eq!(out, [0xffffffff, 0]);
        melt(&[0, 0], &mut out, &[255, 255], &[255, 0], 0xffffff, 255);
        assert_eq!(out, [0xffffffff, 0]);
    }
}
