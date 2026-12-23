//! Рисунок «от руки»: ровные линии превращаются в живые штрихи, а заливка — в штриховку.
//! Одинаковое зерно даёт одинаковый рисунок, поэтому при перерисовке линии не «кипят».

/// Плавный шум: значение в точке `t`, меняется примерно раз в единицу.
fn noise(seed: u32, t: f32) -> f32 {
    let hash = |i: i32| {
        let mut h = (i as u32).wrapping_mul(0x9E37_79B1) ^ seed.wrapping_mul(0x85EB_CA6B);
        h ^= h >> 15; h = h.wrapping_mul(0x2C1B_3C6D); h ^= h >> 12; h = h.wrapping_mul(0x297A_2D39); h ^= h >> 15;
        (h & 0xFFFF) as f32 / 32767.5 - 1.0
    };
    let i = t.floor(); let f = t - i; let k = f * f * (3.0 - 2.0 * f);
    hash(i as i32) * (1.0 - k) + hash(i as i32 + 1) * k
}

const MOST: usize = 4000;

/// Точки через равные промежутки: дрожать должна вся линия, а не только её углы.
fn even(p: &[(f32, f32)], step: f32) -> Vec<(f32, f32, f32)> {
    let mut out = Vec::new(); let mut run = 0.0f32;
    let whole: f32 = p.windows(2).map(|w| (w[1].0 - w[0].0).hypot(w[1].1 - w[0].1)).sum();
    let step = step.max(whole / MOST as f32);
    for w in p.windows(2) {
        let (dx, dy) = (w[1].0 - w[0].0, w[1].1 - w[0].1); let len = dx.hypot(dy);
        if !(len > 0.0 && len.is_finite()) { continue; }
        let n = ((len / step).ceil() as usize).clamp(1, MOST);
        for i in 0..n { let k = i as f32 / n as f32; out.push((w[0].0 + dx * k, w[0].1 + dy * k, run + len * k)); }
        run += len;
    }
    if let Some(l) = p.last() { out.push((l.0, l.1, run)); }
    out
}

/// Живая линия. `rough` — на сколько точек рука уходит в сторону.
pub fn stroke(p: &[(f32, f32)], closed: bool, rough: f32, seed: u32) -> Vec<(f32, f32)> {
    let mut p: Vec<_> = p.iter().copied().filter(|a| a.0.is_finite() && a.1.is_finite()).collect();
    if p.len() < 2 { return p; }
    if closed && p[0] != p[p.len() - 1] { p.push(p[0]); }
    let even = even(&p, 5.0); let whole = even.last().map_or(0.0, |a| a.2);
    // короткая линия дрожит меньше длинной: мелкие детали не должны расплыться
    let amp = rough * (whole / 60.0).clamp(0.25, 1.0);
    even.iter().map(|&(x, y, t)| {
        let slow = t / 46.0; let fast = t / 13.0;
        (x + amp * (noise(seed, slow) * 0.8 + noise(seed ^ 77, fast) * 0.25), y + amp * (noise(seed ^ 1313, slow) * 0.8 + noise(seed ^ 991, fast) * 0.25))
    }).collect()
}

/// Штриховка внутри контуров (правило «чёт-нечет»: дырки остаются дырками).
pub fn hatch(rings: &[Vec<(f32, f32)>], gap: f32, angle: f32) -> Vec<[(f32, f32); 2]> {
    let gap = gap.max(1.0); let (s, c) = angle.sin_cos();
    // повернуть так, чтобы штрихи легли вдоль оси, нарезать строками, повернуть обратно
    let turned: Vec<Vec<(f32, f32)>> = rings.iter().map(|r| r.iter().filter(|a| a.0.is_finite() && a.1.is_finite()).map(|&(x, y)| (x * c + y * s, y * c - x * s)).collect()).collect();
    let ys = turned.iter().flatten().map(|a| a.1);
    let (lo, hi) = ys.fold((f32::MAX, f32::MIN), |a, y| (a.0.min(y), a.1.max(y)));
    let mut out = Vec::new(); if !(hi > lo) || (hi - lo) / gap > MOST as f32 { return out; }
    let mut y = (lo / gap).ceil() * gap; let mut flip = false; let mut xs: Vec<f32> = Vec::new();
    while y < hi && out.len() < MOST {
        xs.clear();
        for r in &turned {
            for i in 0..r.len() {
                let (a, b) = (r[i], r[(i + 1) % r.len()]);
                if (a.1 <= y) != (b.1 <= y) { xs.push(a.0 + (y - a.1) / (b.1 - a.1) * (b.0 - a.0)); }
            }
        }
        xs.sort_by(f32::total_cmp);
        for w in xs.chunks_exact(2) {
            if w[1] - w[0] < 1.0 { continue; }
            let (a, b) = if flip { (w[1], w[0]) } else { (w[0], w[1]) };
            out.push([(a * c - y * s, a * s + y * c), (b * c - y * s, b * s + y * c)]);
        }
        flip = !flip; y += gap;
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    fn square(a: f32, b: f32) -> Vec<(f32, f32)> { vec![(a, a), (b, a), (b, b), (a, b)] }

    #[test]
    fn hand_line_stays_near_and_repeats() {
        let p = square(10.0, 200.0); let a = stroke(&p, true, 2.0, 5);
        assert_eq!(a, stroke(&p, true, 2.0, 5)); assert_ne!(a, stroke(&p, true, 2.0, 6));
        assert!(a.len() > 100);
        for (x, y) in &a { let d = [(x - 10.0).abs(), (x - 200.0).abs(), (y - 10.0).abs(), (y - 200.0).abs()].into_iter().fold(f32::MAX, f32::min); assert!(d < 3.0, "{x} {y}"); }
        assert_eq!(stroke(&p, true, 0.0, 5)[0], (10.0, 10.0));
    }
    #[test]
    fn hatch_keeps_inside_and_skips_holes() {
        for ang in [0.0, 0.7, -0.8, 1.57] {
            let h = hatch(&[square(0.0, 100.0), square(40.0, 60.0)], 7.0, ang); assert!(h.len() > 10, "{ang}");
            for s in &h {
                for k in [0.02, 0.5, 0.98] {
                    let (x, y) = (s[0].0 + (s[1].0 - s[0].0) * k, s[0].1 + (s[1].1 - s[0].1) * k);
                    assert!((-0.1..100.1).contains(&x) && (-0.1..100.1).contains(&y), "{x} {y}");
                    assert!(!((40.1..59.9).contains(&x) && (40.1..59.9).contains(&y)), "дырка {x} {y}");
                }
            }
        }
    }
    #[test]
    fn garbage_is_harmless() {
        assert!(stroke(&[], true, 1.0, 1).is_empty()); assert_eq!(stroke(&[(1.0, 1.0)], false, 1.0, 1).len(), 1);
        stroke(&[(f32::NAN, 0.0), (1.0, f32::INFINITY), (3.0, 3.0), (3.0, 3.0)], true, 9.0, 0);
        assert!(stroke(&[(0.0, 0.0), (1e9, 1e9)], false, 1.0, 1).len() <= MOST + 2);
        assert!(hatch(&[], 5.0, 0.0).is_empty()); assert!(hatch(&[vec![(0.0, 0.0), (1e9, 1e9), (0.0, 1e9)]], 1.0, 0.0).is_empty());
        hatch(&[vec![(f32::NAN, 1.0), (2.0, 2.0)]], 0.0, 0.3);
    }
}
