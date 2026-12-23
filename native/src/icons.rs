//! Значки на картинке: где они стоят и на что похожи. Нужны моделям без зрения — кнопка без подписи получает имя.

pub const N: usize = 24;

fn lum(px: &[u8], a: usize) -> i32 {
    (px[a * 4] as i32 * 29 + px[a * 4 + 1] as i32 * 150 + px[a * 4 + 2] as i32 * 77) >> 8
}

/// Отдельно стоящие небольшие предметы: x, y, ширина, высота. Слова и линии отсеиваются по форме.
pub fn find(px: &[u8], w: usize, h: usize, out: &mut [[i32; 4]]) -> usize {
    let mut on = vec![false; w * h];
    for j in 0..h {
        for i in 0..w {
            let a = j * w + i;
            let v = lum(px, a);
            if i + 1 < w && (v - lum(px, a + 1)).abs() > 22 { on[a] = true; on[a + 1] = true; }
            if j + 1 < h && (v - lum(px, a + w)).abs() > 22 { on[a] = true; on[a + w] = true; }
        }
    }
    let mut n = 0;
    let mut todo = Vec::new();
    for s in 0..w * h {
        if !on[s] { continue; }
        on[s] = false;
        todo.push(s);
        let (mut l, mut t, mut r, mut b, mut c) = (w, h, 0, 0, 0usize);
        while let Some(a) = todo.pop() {
            let (i, j) = (a % w, a / w);
            l = l.min(i); r = r.max(i); t = t.min(j); b = b.max(j); c += 1;
            for q in j.saturating_sub(3)..(j + 4).min(h) {
                for p in i.saturating_sub(3)..(i + 4).min(w) {
                    let k = q * w + p;
                    if on[k] { on[k] = false; todo.push(k); }
                }
            }
        }
        let (bw, bh) = (r + 1 - l, b + 1 - t);
        if n < out.len() && (9..=72).contains(&bw) && (4..=72).contains(&bh) && bw * 2 <= bh * 9 && bh * 2 <= bw * 7 && c * 14 > bw * bh {
            out[n] = [l as i32, t as i32, bw as i32, bh as i32];
            n += 1;
        }
    }
    n
}

/// Рисунок внутри рамки, приведённый к 24×24: фон — ноль, самый заметный цвет — 255. false — там ровное место.
pub fn mask(px: &[u8], w: usize, h: usize, rect: [i32; 4], out: &mut [u8]) -> bool {
    let (l, t) = (rect[0].max(0) as usize, rect[1].max(0) as usize);
    let (r, b) = (((rect[0] + rect[2]).max(0) as usize).min(w), ((rect[1] + rect[3]).max(0) as usize).min(h));
    if r < l + 4 || b < t + 4 || out.len() < N * N { return false; }
    // фон — самый частый цвет по краю
    let mut hist = [0u32; 32];
    for i in l..r { hist[(lum(px, t * w + i) >> 3) as usize] += 1; hist[(lum(px, (b - 1) * w + i) >> 3) as usize] += 1; }
    for j in t..b { hist[(lum(px, j * w + l) >> 3) as usize] += 1; hist[(lum(px, j * w + r - 1) >> 3) as usize] += 1; }
    let back = hist.iter().enumerate().max_by_key(|x| *x.1).map_or(0, |x| x.0 as i32 * 8 + 4);
    let far = |i: usize, j: usize| ((lum(px, j * w + i) - back).abs() - 10).max(0);
    let mut top = 0;
    for j in t..b { for i in l..r { top = top.max(far(i, j)); } }
    if top < 24 { return false; }
    // сам рисунок без пустых полей
    let (mut x0, mut y0, mut x1, mut y1) = (r, b, l, t);
    for j in t..b { for i in l..r { if far(i, j) * 4 > top { x0 = x0.min(i); x1 = x1.max(i + 1); y0 = y0.min(j); y1 = y1.max(j + 1); } } }
    if x1 < x0 + 3 || y1 < y0 + 1 { return false; }
    let side = (x1 - x0).max(y1 - y0) as f32;
    let (cx, cy) = ((x0 + x1) as f32 / 2.0, (y0 + y1) as f32 / 2.0);
    let step = side / N as f32;
    for q in 0..N {
        for p in 0..N {
            // среднее по клетке: толщина линий у разных значков разная
            let mut sum = 0.0;
            for k in 0..9 {
                let x = cx - side / 2.0 + (p as f32 + (k % 3) as f32 / 3.0 + 0.17) * step;
                let y = cy - side / 2.0 + (q as f32 + (k / 3) as f32 / 3.0 + 0.17) * step;
                if x >= x0 as f32 && y >= y0 as f32 && x < x1 as f32 && y < y1 as f32 { sum += far(x as usize, y as usize) as f32; }
            }
            out[q * N + p] = (sum / 9.0 * 255.0 / top as f32).min(255.0) as u8;
        }
    }
    true
}

fn soft(m: &[u8]) -> [f32; N * N] {
    let mut o = [0.0; N * N];
    for q in 0..N { for p in 0..N {
        let (mut s, mut c) = (0.0, 0.0);
        for j in q.saturating_sub(1)..(q + 2).min(N) { for i in p.saturating_sub(1)..(p + 2).min(N) { let k = if i == p && j == q { 2.0 } else { 1.0 }; s += m[j * N + i] as f32 * k; c += k; } }
        o[q * N + p] = s / c;
    } }
    let mean = o.iter().sum::<f32>() / o.len() as f32;
    let len = o.iter().map(|v| (v - mean) * (v - mean)).sum::<f32>().sqrt().max(1e-3);
    for v in &mut o { *v = (*v - mean) / len; }
    o
}

/// Самый похожий образец и насколько он похож (0…1); уверенность ниже, если рядом есть почти такой же.
pub fn alike(m: &[u8], all: &[u8]) -> Option<(usize, f32)> {
    if m.len() < N * N || all.len() < N * N { return None; }
    let me = soft(m);
    let (mut best, mut at, mut next) = (-1.0f32, 0, -1.0f32);
    for (k, x) in all.chunks_exact(N * N).enumerate() {
        let s: f32 = soft(x).iter().zip(&me).map(|(a, b)| a * b).sum();
        if s > best { next = best; best = s; at = k; } else if s > next { next = s; }
    }
    Some((at, if best - next < 0.02 { best - 0.1 } else { best }))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn canvas() -> Vec<u8> { vec![40; 200 * 100 * 4] }
    fn dot(p: &mut [u8], x: usize, y: usize, v: u8) { for k in 0..3 { p[(y * 200 + x) * 4 + k] = v; } }
    fn plus(p: &mut [u8], x: usize, y: usize, n: usize, thick: usize, v: u8) {
        for a in 0..n { for t in 0..thick { dot(p, x + a, y + n / 2 - thick / 2 + t, v); dot(p, x + n / 2 - thick / 2 + t, y + a, v); } }
    }
    fn cross(p: &mut [u8], x: usize, y: usize, n: usize, v: u8) { for a in 0..n { for t in 0..2 { dot(p, x + (a + t).min(n - 1), y + a, v); dot(p, x + n - 1 - (a + t).min(n - 1), y + a, v); } } }

    #[test]
    fn finds_and_names() {
        let mut p = canvas();
        plus(&mut p, 20, 20, 16, 2, 230);
        cross(&mut p, 120, 40, 18, 230);
        for x in 10..190 { dot(&mut p, x, 90, 200); }   // линия — не значок
        let mut r = [[0; 4]; 16];
        assert_eq!(find(&p, 200, 100, &mut r), 2);
        assert!((r[0][0] - 20).abs() < 3 && (r[1][0] - 120).abs() < 3, "{r:?}");
        // образцы другого размера, толщины и цвета
        let mut t = vec![250; 200 * 100 * 4];
        plus(&mut t, 20, 20, 40, 4, 20);
        cross(&mut t, 100, 20, 40, 20);
        let mut all = vec![0; N * N * 2];
        assert!(mask(&t, 200, 100, [16, 16, 48, 48], &mut all[..N * N]));
        assert!(mask(&t, 200, 100, [96, 16, 48, 48], &mut all[N * N..]));
        let mut m = vec![0; N * N];
        for (k, q) in [(0, r[0]), (1, r[1])] {
            assert!(mask(&p, 200, 100, [q[0] - 2, q[1] - 2, q[2] + 4, q[3] + 4], &mut m));
            let (at, s) = alike(&m, &all).unwrap();
            assert!(at == k && s > 0.6, "{at} {s}");
        }
    }

    #[test]
    fn odd_input_is_fine() {
        let p = canvas();
        let mut m = vec![0; N * N];
        assert!(!mask(&p, 200, 100, [10, 10, 30, 30], &mut m));
        for r in [[-50, -50, 20, 20], [190, 90, 500, 500], [0, 0, 0, 0], [i32::MAX - 5, 0, 1, 9]] { mask(&p, 200, 100, r, &mut m); }
        assert_eq!(find(&p, 200, 100, &mut []), 0);
        assert!(alike(&m, &[]).is_none());
    }
}
