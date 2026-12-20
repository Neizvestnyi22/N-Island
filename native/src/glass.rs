//! Стекло острова: насыщенность фона и линза по кромке.
//! Формула изгиба и блика — из проекта Glisse (Kelvin Zhang, лицензия MIT), github.com/0kzh/glisse.

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Lens {
    /// Где лежит снимок относительно острова.
    pub x: f64,
    pub y: f64,
    pub aw: f64,
    pub ah: f64,
    /// Размер и скругление острова.
    pub w: f64,
    pub h: f64,
    pub radius: f64,
    /// Ширина кромки, сила изгиба, расхождение цветов, яркость блика.
    pub depth: f64,
    pub bend: f64,
    pub split: f64,
    pub shine: f64,
    pub tint_a: f64,
    /// 0xRRGGBB.
    pub tint: u32,
    /// Верхний край уходит за экран и не преломляет.
    pub flat_top: i32,
}

/// Яркость и насыщенность фона под стеклом.
#[inline(always)]
pub fn vibrant(px: &mut [u32], sat: f64, lift: f64) {
    // целые числа, 16 бит после запятой: ошибка не больше единицы, зато без дробей и ветвлений
    let k = (sat.clamp(0.0, 8.0) * 4096.0) as i32;
    let add = (lift.clamp(-255.0, 255.0) * 65536.0) as i32;
    for p in px {
        let (r, g, b) = ((*p >> 16 & 255) as i32, (*p >> 8 & 255) as i32, (*p & 255) as i32);
        let l = r * 19595 + g * 38470 + b * 7471; // 0,299 · 0,587 · 0,114
        let gray = l >> 8;
        let one = |c: i32| -> u32 {
            let v = l + (((c << 8) - gray) * k >> 4) + add; // |c−gray| < 2¹⁶, k ≤ 2¹⁵
            (v >> 16).clamp(0, 255) as u32
        };
        *p = 0xFF00_0000 | one(r) << 16 | one(g) << 8 | one(b);
    }
}

fn sign(v: f64) -> f64 {
    if v > 0.0 { 1.0 } else if v < 0.0 { -1.0 } else { 0.0 }
}

struct Shot<'a> {
    px: &'a [u32],
    w: usize,
    h: usize,
    kx: f64,
    ky: f64,
    x: f64,
    y: f64,
}

impl Shot<'_> {
    /// Цвет снимка в точке острова, между пикселями — плавно.
    #[inline(always)]
    fn at<const N: usize>(&self, x: f64, y: f64, shifts: [u32; N]) -> [f64; N] {
        let px = ((x - self.x) * self.kx - 0.5).clamp(0.0, (self.w as f64 - 1.001).max(0.0));
        let py = ((y - self.y) * self.ky - 0.5).clamp(0.0, (self.h as f64 - 1.001).max(0.0));
        let (ix, iy) = (px as usize, py as usize);
        let (fx, fy) = (px - ix as f64, py - iy as f64);
        let (nx, ny) = ((ix + 1).min(self.w - 1), (iy + 1).min(self.h - 1) * self.w);
        let iy = iy * self.w;
        let (a, b, c, d) = (self.px[iy + ix], self.px[iy + nx], self.px[ny + ix], self.px[ny + nx]);
        let (wa, wb, wc, wd) = ((1.0 - fx) * (1.0 - fy), fx * (1.0 - fy), (1.0 - fx) * fy, fx * fy);
        let one = |s: u32| (a >> s & 255) as f64 * wa + (b >> s & 255) as f64 * wb + (c >> s & 255) as f64 * wc + (d >> s & 255) as f64 * wd;
        shifts.map(one)
    }
}

/// Рисует в `dst` (BGRA с предумноженной прозрачностью) только полоску у края. `dst` должен прийти обнулённым.
pub fn bend(src: &[u32], sw: usize, sh: usize, dst: &mut [u32], w: usize, h: usize, p: &Lens) -> bool {
    let all = [p.x, p.y, p.aw, p.ah, p.w, p.h, p.radius, p.depth, p.bend, p.split, p.shine, p.tint_a];
    if all.iter().any(|v| !v.is_finite()) || p.aw <= 0.0 || p.ah <= 0.0 || p.depth <= 0.0 || p.w <= 0.0 || p.h <= 0.0 {
        return false;
    }
    let shot = Shot { px: src, w: sw, h: sh, kx: sw as f64 / p.aw, ky: sh as f64 / p.ah, x: p.x, y: p.y };
    let depth = p.depth;
    // у чёлки без верхнего края фигура продолжается вверх — там кромки нет
    let lift = if p.flat_top != 0 { p.radius * 2.0 + depth * 2.0 + 40.0 } else { 0.0 };
    let (hx, hy) = (p.w / 2.0, (p.h + lift) / 2.0);
    let (cx, cy) = (hx, p.h - hy);
    let radius = p.radius.max(0.0).min(hx.min(hy));
    let turn = radius.max(depth.min(hx.min(hy)));
    let ta = p.tint_a.clamp(0.0, 1.0);
    let tint = [(p.tint >> 16 & 255) as f64, (p.tint >> 8 & 255) as f64, (p.tint & 255) as f64];
    // дальше этого расстояния от левого и правого края в средних строках кромки точно нет
    let side = (depth.max(radius) + 2.0).ceil() as usize;

    let line = |y: usize, row: &mut [u32]| {
        let fy = y as f64 + 0.5 - cy;
        let middle = fy.abs() - hy + radius.max(depth) < 0.0;
        let (a, b) = if middle && side * 2 < w { (side, w - side) } else { (w, w) };
        for x in (0..a).chain(b..w) {
            let fx = x as f64 + 0.5 - cx;
            let (qx, qy) = (fx.abs() - hx + radius, fy.abs() - hy + radius);
            let (ux, uy) = (qx.max(0.0), qy.max(0.0));
            let edge = (ux * ux + uy * uy).sqrt() + qx.max(qy).min(0.0) - radius;
            if edge > 1.0 || -edge >= depth {
                continue;
            }
            let (tx, ty) = (fx.abs() - hx + turn, fy.abs() - hy + turn);
            let (ox, oy) = if tx > 0.0 && ty > 0.0 {
                let l = (tx * tx + ty * ty).sqrt();
                (sign(fx) * tx / l, sign(fy) * ty / l)
            } else if tx > ty {
                (sign(fx), 0.0)
            } else {
                (0.0, sign(fy))
            };

            let t = (-edge / depth).clamp(0.0, 1.0);
            let pull = p.bend * (1.0 - ((2.0 - t) * t).sqrt());
            let (bx, by) = (x as f64 + 0.5 - ox * pull, y as f64 + 0.5 - oy * pull);
            let mut c = shot.at(bx, by, [16, 8, 0]);
            let s = pull * p.split;
            if s > 0.4 {
                let (dx, dy) = (ox * s, oy * s);
                c[0] = (shot.at(bx + dx, by + dy, [16])[0] + shot.at(bx + dx * 0.5, by + dy * 0.5, [16])[0]) / 2.0;
                c[2] = (shot.at(bx - dx, by - dy, [0])[0] + shot.at(bx - dx * 0.5, by - dy * 0.5, [0])[0]) / 2.0;
            }

            // тонкая линия по краю и мягкое свечение внутри: ярче к свету сверху-слева, слабее — отражение снизу-справа
            let line = (1.0 + edge / 1.3).clamp(0.0, 1.0);
            let glow = (1.0 + edge / 9.0).clamp(0.0, 1.0);
            let dir = (ox + oy) * 0.7071;
            let lit = p.shine * (0.3 + 0.7 * (-dir).clamp(0.0, 1.0).max(0.6 * dir.clamp(0.0, 1.0))) * (line * line).max(0.45 * glow * glow);

            let mut al = if t < 0.45 { 1.0 } else { 1.0 - (t - 0.45) / 0.55 };
            al = al * al * (3.0 - 2.0 * al) * (1.0 - edge).clamp(0.0, 1.0);
            let mut out = ((al * 255.0) as u32) << 24;
            for (i, sh) in [16u32, 8, 0].into_iter().enumerate() {
                let mut v = c[i] + (tint[i] - c[i]) * ta;
                v += (255.0 - v) * lit;
                out |= ((v * al).clamp(0.0, 255.0) as u32) << sh;
            }
            row[x] = out;
        }
    };

    // строки у верхнего и нижнего края в десятки раз тяжелее средних, поэтому потоки берут их по одной из общей очереди
    let threads = if w * h < 40_000 { 1 } else { std::thread::available_parallelism().map_or(1, |n| n.get()).clamp(1, 4) };
    let rows = std::sync::Mutex::new(dst.chunks_exact_mut(w).take(h).enumerate());
    let work = || {
        loop {
            let next = rows.lock().unwrap().next();
            let Some((y, row)) = next else { return };
            line(y, row);
        }
    };
    std::thread::scope(|s| {
        for _ in 1..threads {
            let _ = std::thread::Builder::new().stack_size(128 << 10).spawn_scoped(s, work);
        }
        work();
    });
    true
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn bend_touches_only_the_rim() {
        let (w, h) = (400usize, 200usize);
        let src = vec![0xFF40_80C0u32; 100 * 50];
        let mut dst = vec![0u32; w * h];
        let mut p = Lens { x: 0.0, y: 0.0, aw: 400.0, ah: 200.0, w: 400.0, h: 200.0, radius: 30.0, depth: 18.0, bend: 20.0, split: 0.2, shine: 0.0, tint_a: 0.0, tint: 0, flat_top: 0 };
        assert!(bend(&src, 100, 50, &mut dst, w, h, &p));
        assert_eq!(dst[100 * w + 200], 0); // середина пустая
        assert_eq!(dst[0], 0); // за скруглением тоже
        let edge = dst[100 * w + 3];
        assert!(edge >> 24 > 250 && (edge >> 8 & 255).abs_diff(0x80) <= 2, "{edge:08X}");
        p.depth = f64::NAN;
        assert!(!bend(&src, 100, 50, &mut dst, w, h, &p));
    }

    #[test]
    fn extreme_vibrance_does_not_overflow() {
        for sat in [0.0, 1.0, 2.2, 8.0, 99.0] {
            let mut px = [0xFFFF_0000u32, 0xFF00_00FF, 0xFFFF_FFFF, 0xFF00_0000, 0xFF80_8080];
            vibrant(&mut px, sat, 6.0);
            assert_eq!(px[2], 0xFFFF_FFFF);
            assert!((px[4] & 255).abs_diff(0x86) <= 1);
        }
    }
}
