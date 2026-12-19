//! Уменьшение кадра экрана для записи: каждый пиксель — среднее по площади, мелкий текст не рябит.

/// Какие исходные строки (столбцы) и с каким весом (сумма 256) входят в один новый.
fn plan(src: usize, dst: usize) -> Vec<(usize, Vec<u32>)> {
    let k = src as f64 / dst as f64;
    (0..dst)
        .map(|i| {
            let (a, b) = (i as f64 * k, ((i + 1) as f64 * k).min(src as f64));
            let from = (a as usize).min(src - 1);
            let to = (b.ceil() as usize).clamp(from + 1, src);
            let mut w: Vec<u32> = (from..to)
                .map(|j| (((b.min(j as f64 + 1.0) - a.max(j as f64)) / k).max(0.0) * 256.0).round() as u32)
                .collect();
            // округление могло увести сумму на единицу-две — поправляем самый большой вес, иначе кадр темнеет
            let sum: u32 = w.iter().sum();
            if let Some(big) = w.iter_mut().max() {
                *big = (*big + 256).saturating_sub(sum);
            }
            (from, w)
        })
        .collect()
}

#[inline(always)]
pub fn shrink_flip(src: &[u8], sw: usize, sh: usize, stride: usize, dst: &mut [u8], dw: usize, dh: usize) {
    let line = |y: usize| &src[y * stride..y * stride + sw * 4];
    if (sw, sh) == (dw, dh) {
        for (y, out) in dst.chunks_exact_mut(dw * 4).rev().enumerate() {
            out.copy_from_slice(line(y));
        }
        return;
    }
    let (rows, cols) = (plan(sh, dh), plan(sw, dw));
    let mut acc = vec![0u16; sw * 4]; // 255·256 помещается в 16 бит — компилятор считает по 8 каналов сразу
    for (out, (from, weights)) in dst.chunks_exact_mut(dw * 4).rev().zip(&rows) {
        acc.fill(0);
        for (j, &w) in weights.iter().enumerate() {
            let w = w as u16;
            for (a, &s) in acc.iter_mut().zip(line(from + j)) {
                *a = a.wrapping_add((s as u16).wrapping_mul(w));
            }
        }
        for (px, (from, weights)) in out.chunks_exact_mut(4).zip(&cols) {
            let mut c = [32768u32; 3];
            for (s, &w) in acc[from * 4..].chunks_exact(4).zip(weights) {
                c[0] += s[0] as u32 * w;
                c[1] += s[1] as u32 * w;
                c[2] += s[2] as u32 * w;
            }
            px.copy_from_slice(&[(c[0] >> 16) as u8, (c[1] >> 16) as u8, (c[2] >> 16) as u8, 255]);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn weights_always_sum_to_256() {
        for (s, d) in [(1920, 1280), (2560, 1280), (3840, 1280), (1366, 1280), (1080, 720), (7, 5), (5, 1)] {
            for (from, w) in plan(s, d) {
                assert_eq!(w.iter().sum::<u32>(), 256);
                assert!(from + w.len() <= s);
            }
        }
    }

    #[test]
    fn flat_color_stays_and_rows_flip() {
        let (sw, sh) = (30, 20);
        let src: Vec<u8> = (0..sh).flat_map(|y| [if y < 10 { 255 } else { 0 }; 4].repeat(sw)).collect();
        for (dw, dh) in [(20, 10), (30, 20)] {
            let mut out = vec![7u8; dw * dh * 4];
            shrink_flip(&src, sw, sh, sw * 4, &mut out, dw, dh);
            assert_eq!(out[0], 0); // верх источника — внизу
            assert_eq!(out[out.len() - 4], 255);
        }
    }
}
