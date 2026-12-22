//! Тема «Жидкое стекло»: изогнутые стеклянные грани, за которыми светятся размытые огни.
//! Каждая грань — выпуклая линза: сдвигает то, что за ней, причём красный, зелёный и синий — чуть по-разному, поэтому
//! радуга появляется сама и только на изломах. Картинка полупрозрачная: под ней настоящий преломлённый стол.

type V3 = [f32; 3];

fn rgb(c: u32) -> V3 { [(c >> 16 & 255) as f32 / 255.0, (c >> 8 & 255) as f32 / 255.0, (c & 255) as f32 / 255.0] }
fn smooth(a: f32, b: f32, v: f32) -> f32 { let t = ((v - a) / (b - a)).clamp(0.0, 1.0); t * t * (3.0 - 2.0 * t) }

/// Огни за стеклом: место (доля ширины и высоты), размах по двум осям, какой цвет (1 — сияние, 2 — второй, 3 — белый), сила.
const LIGHTS: [(f32, f32, f32, f32, usize, f32); 9] = [
    (0.04, 0.95, 0.50, 0.42, 1, 0.75), (0.16, 0.10, 0.34, 0.26, 3, 0.42), (0.27, 0.78, 0.36, 0.34, 2, 0.72),
    (0.43, 0.20, 0.42, 0.30, 1, 0.62), (0.52, 1.00, 0.36, 0.26, 3, 0.40), (0.63, 0.42, 0.34, 0.40, 2, 0.60),
    (0.76, 0.95, 0.44, 0.34, 1, 0.78), (0.86, 0.12, 0.36, 0.30, 3, 0.46), (0.98, 0.62, 0.38, 0.40, 2, 0.70),
];

/// Цвет того, что за стеклом.
fn light_at(u: f32, v: f32, aspect: f32, colors: &[V3; 4]) -> V3 {
    let mut s = colors[0];
    for &(x, y, rx, ry, which, power) in &LIGHTS {
        let (dx, dy) = ((u - x * aspect) / rx, (v - y) / ry);
        let q = dx * dx + dy * dy;
        if q < 9.0 {
            let k = power * 1.25 * (-q).exp();
            for (s, c) in s.iter_mut().zip(colors[which]) { *s += c * k; }
        }
    }
    s
}

/// Огни размыты, поэтому считаем их редкой сеткой, а между узлами берём среднее: в несколько раз быстрее.
struct Behind {
    cols: usize,
    data: Vec<V3>,
}

impl Behind {
    const STEP: f32 = 24.0;   // узлов на высоту картинки
    const PAD: f32 = 0.9;     // запас по краям: грани заглядывают за картинку

    fn new(aspect: f32, colors: &[V3; 4]) -> Self {
        let cols = ((aspect + 2.0 * Self::PAD) * Self::STEP) as usize + 2;
        let rows = ((1.0 + 2.0 * Self::PAD) * Self::STEP) as usize + 2;
        let data = (0..rows * cols)
            .map(|i| {
                let (u, v) = ((i % cols) as f32 / Self::STEP - Self::PAD, (i / cols) as f32 / Self::STEP - Self::PAD);
                light_at(u, v, aspect, colors)
            })
            .collect();
        Self { cols, data }
    }

    #[inline(always)]
    fn at(&self, u: f32, v: f32, ch: usize) -> f32 {
        let rows = self.data.len() / self.cols;
        let x = ((u + Self::PAD) * Self::STEP).clamp(0.0, self.cols as f32 - 1.001);
        let y = ((v + Self::PAD) * Self::STEP).clamp(0.0, rows as f32 - 1.001);
        let (i, j) = (x as usize, y as usize);
        let (fx, fy, k) = (x - i as f32, y - j as f32, j * self.cols + i);
        let d = &self.data;
        (d[k][ch] * (1.0 - fx) + d[k + 1][ch] * fx) * (1.0 - fy) + (d[k + self.cols][ch] * (1.0 - fx) + d[k + self.cols + 1][ch] * fx) * fy
    }
}

/// Номер грани (целая часть), место внутри неё (дробная) и наклон поля по двум осям.
#[inline]
fn ridge(u: f32, v: f32) -> (f32, f32, f32) {
    let (s1, c1) = (v * 2.5 + u * 0.85 + 0.6).sin_cos();
    let (s2, c2) = (u * 1.9 - v * 1.7).sin_cos();
    (2.05 * u + 0.80 * v + 0.56 * s1 + 0.34 * s2, 2.05 + 0.476 * c1 + 0.646 * c2, 0.80 + 1.4 * c1 - 0.578 * c2)
}

/// Цвета: глубина, сияние, второй оттенок, свет.
pub fn draw(px: &mut [u32], w: usize, h: usize, colors: &[u32], fade_top: bool) {
    let c: [V3; 4] = std::array::from_fn(|i| rgb(colors[i.min(colors.len() - 1)]));
    let behind = Behind::new(w as f32 / h as f32, &c);
    let threads = std::thread::available_parallelism().map_or(1, |n| n.get()).min(4);
    let rows = h.div_ceil(threads);
    std::thread::scope(|s| {
        for (part, chunk) in px.chunks_mut(rows * w).enumerate() {
            let behind = &behind;
            s.spawn(move || {
                for (n, line) in chunk.chunks_mut(w).enumerate() {
                    row(line, part * rows + n, h, behind, c[3], fade_top);
                }
            });
        }
    });
}

fn row(line: &mut [u32], y: usize, h: usize, behind: &Behind, light: V3, fade_top: bool) {
    let hf = h as f32;
    let v = (y as f32 + 0.5) / hf;
    let top = if fade_top { smooth(0.02, 0.32, v) } else { 1.0 };
    let mut noise = 2463534242u32 ^ (y as u32 + 1).wrapping_mul(0x9E37_79B9);
    for (x, out) in line.iter_mut().enumerate() {
        let u = (x as f32 + 0.5) / hf;
        let (r, gx, gy) = ridge(u, v);
        let slope = (gx * gx + gy * gy).sqrt().max(1e-3);
        let (nx, ny) = (gx / slope, gy / slope);

        // поперёк грани: −1 у левого края, 1 у правого; поверхность выпуклая и круче к краям
        let t = (r - r.floor()) * 2.0 - 1.0;
        let bend = t * t * t * 0.62 + t * 0.30;
        let wide = 0.5 / slope;
        let push = |k: f32| (u - nx * bend * wide * k, v - ny * bend * wide * k);
        let mut col: V3 = std::array::from_fn(|ch| {
            let (a, b) = push(2.5 + ch as f32 * 0.62);   // синий преломляется сильнее красного
            behind.at(a, b, ch)
        });

        // расстояние до стыка граней в точках
        let gap = (1.0 - t.abs()) * wide * hf;
        // тень у дальнего края грани и свет у ближнего — от этого стекло кажется толстым
        let thick = 0.72 + 0.28 * smooth(-1.0, 0.7, -t) - 0.34 * smooth(0.35, 1.0, t);
        for c in &mut col { *c *= thick; }
        let near = if t < 0.0 { 1.0 } else { 0.0 };
        let along = 0.40 + 0.60 * (0.5 + 0.5 * (u * 1.7 - v * 2.3 + r.floor() * 2.1).sin());   // блик идёт вдоль края неровно
        let edge = near * (-((gap - 2.0) / 1.15).powi(2)).exp() * along;
        let sheen = near * (-gap / 9.0).exp() * 0.16 * along;
        let seam = (1.0 - near) * (-gap / 2.2).exp() * 0.55;
        for (c, l) in col.iter_mut().zip(light) {
            *c = *c * (1.0 - seam) + l * (edge * 0.92 + sheen);
        }

        let bright = col[0].max(col[1]).max(col[2]).min(1.0);
        let alpha = ((0.46 + 0.54 * bright + 0.25 * seam) * top).clamp(0.0, 1.0);
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        let dither = ((noise & 255) as f32 / 255.0 - 0.5) / 255.0;
        // мягкое плечо: яркие места не выгорают
        let byte = |v: f32| ((v / (1.0 + 0.18 * v) + dither).clamp(0.0, 1.0) * alpha * 255.0) as u32;
        *out = ((alpha * 255.0) as u32) << 24 | byte(col[0]) << 16 | byte(col[1]) << 8 | byte(col[2]);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const LOOK: [u32; 4] = [0x07090D, 0x3FB9C9, 0xFF8A5C, 0xF4FAFF];

    #[test]
    fn solid_and_soft() {
        let (w, h) = (416, 108);
        let mut px = vec![0u32; w * h];
        draw(&mut px, w, h, &LOOK, true);
        assert!(px[..w].iter().all(|p| p >> 24 < 8), "верх прозрачный — там край экрана");
        assert!(px[w * (h - 1)..].iter().all(|p| p >> 24 > 90));
        assert!(px.iter().all(|p| (p >> 16 & 255).max(p >> 8 & 255).max(p & 255) <= p >> 24), "цвет умножен на прозрачность");
    }

    /// Лист: на сером, тёмном и светлом столе.
    #[test]
    #[ignore]
    fn sheet() {
        let Ok(out) = std::env::var("NI_SHEET") else { return };
        let (w, h) = (832usize, 216usize);
        let mut px = vec![0u32; w * h];
        let t = std::time::Instant::now();
        draw(&mut px, w, h, &LOOK, false);
        println!("{:?}", t.elapsed());
        let mut all = Vec::with_capacity(w * h * 12);
        for bg in [0x101114u32, 0x6B7F8C, 0xDDE4EA] {
            for p in &px {
                let a = p >> 24;
                for s in [0, 8, 16] { all.push(((p >> s & 255) + (bg >> s & 255) * (255 - a) / 255).min(255) as u8); }
                all.push(255);
            }
        }
        let mut f = vec![b'B', b'M'];
        f.extend((54 + all.len() as u32).to_le_bytes());
        f.extend([0; 4]);
        f.extend(54u32.to_le_bytes());
        f.extend(40u32.to_le_bytes());
        f.extend((w as i32).to_le_bytes());
        f.extend((-((h * 3) as i32)).to_le_bytes());
        f.extend(1u16.to_le_bytes());
        f.extend(32u16.to_le_bytes());
        f.extend([0; 24]);
        f.extend(all);
        std::fs::write(out, f).unwrap();
    }
}
