//! Экран для Slipstream: что изменилось после действия и уменьшенная картинка для модели.

/// Доля изменившихся клеток и прямоугольник изменений (в пикселях). Мелкое дрожание (курсор, сглаживание) не считаем.
pub fn diff(a: &[u8], b: &[u8], w: usize, h: usize, rect: &mut [i32; 4]) -> f32 {
    const CELL: usize = 16;
    let (cols, rows) = (w.div_ceil(CELL), h.div_ceil(CELL));
    let (mut hit, mut x0, mut y0, mut x1, mut y1) = (0usize, w, h, 0usize, 0usize);
    for cy in 0..rows {
        for cx in 0..cols {
            let (l, t) = (cx * CELL, cy * CELL);
            let (r, d) = ((l + CELL).min(w), (t + CELL).min(h));
            let mut sum = 0u32;
            for y in (t..d).step_by(2) {
                let (pa, pb) = (&a[(y * w + l) * 4..(y * w + r) * 4], &b[(y * w + l) * 4..(y * w + r) * 4]);
                for (p, q) in pa.chunks_exact(8).zip(pb.chunks_exact(8)) { sum += p[0].abs_diff(q[0]) as u32 + p[1].abs_diff(q[1]) as u32 + p[2].abs_diff(q[2]) as u32; }
            }
            if sum > 700 { hit += 1; x0 = x0.min(l); y0 = y0.min(t); x1 = x1.max(r); y1 = y1.max(d); }
        }
    }
    *rect = if hit > 0 { [x0 as i32, y0 as i32, x1 as i32, y1 as i32] } else { [0; 4] };
    hit as f32 / (cols * rows).max(1) as f32
}

/// Границы предмета под точкой: контрастные пиксели, лежащие близко друг к другу, — одна вещь (кнопка, значок, строка).
/// None — рядом пусто или предмет не помещается в кусок картинки: тогда лучше сказать «не знаю», чем обвести что попало.
pub fn snap(px: &[u8], w: usize, h: usize, x: usize, y: usize) -> Option<[i32; 4]> {
    const GX: usize = 6; const GY: usize = 4; const NEAR: usize = 14;
    let far = |a: usize, b: usize| (0..3).any(|k| px[a * 4 + k].abs_diff(px[b * 4 + k]) > 26);
    let mut on = vec![false; w * h];
    for j in 0..h { for i in 0..w { let a = j * w + i; if i + 1 < w && far(a, a + 1) { on[a] = true; on[a + 1] = true; } if j + 1 < h && far(a, a + w) { on[a] = true; on[a + w] = true; } } }
    // ближайший к точке контрастный пиксель
    let mut seed = None; let mut best = (NEAR * NEAR + 1) as i64;
    for j in y.saturating_sub(NEAR)..(y + NEAR + 1).min(h) { for i in x.saturating_sub(NEAR)..(x + NEAR + 1).min(w) { let d = (i as i64 - x as i64).pow(2) + (j as i64 - y as i64).pow(2); if on[j * w + i] && d < best { best = d; seed = Some(j * w + i); } } }
    let mut whole = |seed: usize| {
    let mut todo = vec![seed]; on[seed] = false;
    let (mut l, mut t, mut r, mut b) = (w, h, 0, 0);
    while let Some(a) = todo.pop() {
        let (i, j) = (a % w, a / w); l = l.min(i); r = r.max(i); t = t.min(j); b = b.max(j);
        for q in j.saturating_sub(GY)..(j + GY + 1).min(h) { for p in i.saturating_sub(GX)..(i + GX + 1).min(w) { let n = q * w + p; if on[n] { on[n] = false; todo.push(n); } } }
    }
    // дальше влево — может быть край кнопки, внутри которой лежит этот значок
    let next = (l.saturating_sub(90)..l).rev().map(|i| (t + b) / 2 * w + i).find(|&a| on[a]);
    ((l, t, r, b), next)
    };
    let (mut at, mut next) = whole(seed?);
    for _ in 0..3 {
        let Some(n) = next else { break };
        let (o, more) = whole(n);
        if o.0 < at.0 && o.1 < at.1 && o.2 > at.2 && o.3 > at.3 { if o.3 - o.1 < 130 { at = o; } break; }
        next = more;
    }
    let (l, t, r, b) = at;
    let (bw, bh) = (r + 1 - l, b + 1 - t);
    let sides = (l == 0) as u8 + (t == 0) as u8 + (r + 1 == w) as u8 + (b + 1 == h) as u8;
    (bw >= 5 && bh >= 5 && sides < 2 && bw * bh < w * h * 6 / 10).then_some([l as i32, t as i32, bw as i32, bh as i32])
}

/// Уменьшение усреднением: мелкий текст остаётся читаемым, в отличие от выборки точек.
pub fn shrink(src: &[u8], w: usize, h: usize, dst: &mut [u8], dw: usize, dh: usize) {
    let edge = |i: usize, n: usize, d: usize| i * n * 256 / d;
    for y in 0..dh {
        let (ya, yb) = (edge(y, h, dh), edge(y + 1, h, dh));
        for x in 0..dw {
            let (xa, xb) = (edge(x, w, dw), edge(x + 1, w, dw));
            let mut sum = [0u64; 3];
            let mut all = 0u64;
            for sy in ya / 256..yb.div_ceil(256).min(h) {
                let ky = ((sy + 1) * 256).min(yb) - (sy * 256).max(ya);
                for sx in xa / 256..xb.div_ceil(256).min(w) {
                    let k = (ky * (((sx + 1) * 256).min(xb) - (sx * 256).max(xa))) as u64;
                    let p = (sy * w + sx) * 4;
                    for c in 0..3 { sum[c] += src[p + c] as u64 * k; }
                    all += k;
                }
            }
            let q = (y * dw + x) * 4;
            for c in 0..3 { dst[q + c] = (sum[c] / all.max(1)) as u8; }
            dst[q + 3] = 255;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn snap_finds_the_thing() {
        let (w, h) = (300, 200); let mut p = vec![30u8; w * h * 4];
        let mut fill = |x0: usize, y0: usize, x1: usize, y1: usize, c: u8| for y in y0..y1 { for x in x0..x1 { p[(y * w + x) * 4..][..3].fill(c); } };
        fill(100, 60, 180, 90, 200); fill(120, 70, 130, 80, 20); fill(230, 60, 250, 80, 180);
        for (x, y) in [(140, 75), (125, 75), (101, 61), (179, 89), (95, 75)] { let b = snap(&p, w, h, x, y); if let Some([l, t, bw, bh]) = b { assert!((99..=100).contains(&l) && (59..=60).contains(&t) && (80..=82).contains(&bw) && (30..=32).contains(&bh), "{b:?}"); } else { assert!(x == 140, "{x}"); } }
        assert!(snap(&p, w, h, 240, 70).is_some_and(|b| (229..=230).contains(&b[0]) && b[2] <= 22));
        assert_eq!(snap(&p, w, h, 40, 150), None); assert_eq!(snap(&vec![9; 32 * 32 * 4], 32, 32, 0, 0), None);
    }
    #[test]
    fn finds_change() {
        let (w, h) = (200, 120);
        let a = vec![40u8; w * h * 4];
        let mut b = a.clone();
        let mut r = [0; 4];
        assert_eq!(diff(&a, &b, w, h, &mut r), 0.0);
        for y in 50..70 { for x in 100..140 { b[(y * w + x) * 4] = 250; b[(y * w + x) * 4 + 1] = 250; } }
        let share = diff(&a, &b, w, h, &mut r);
        assert!(share > 0.0 && share < 0.2 && r[0] <= 100 && r[2] >= 140 && r[1] <= 50 && r[3] >= 70, "{share} {r:?}");
    }
    #[test]
    fn keeps_average() {
        let (w, h) = (101, 67);
        let src: Vec<u8> = (0..w * h).flat_map(|i| [if i % 2 == 0 { 0 } else { 200 }, 90, 10, 255]).collect();
        let (dw, dh) = (33, 20);
        let mut dst = vec![0; dw * dh * 4];
        shrink(&src, w, h, &mut dst, dw, dh);
        assert!(dst.chunks(4).all(|p| p[0].abs_diff(100) < 30 && p[1] == 90 && p[2] == 10 && p[3] == 255));
    }
}
