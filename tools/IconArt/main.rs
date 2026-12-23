//! Значок N-Island: чёрный островок, как на экране, внутри Капля стоит на названии программы, рядом столбики
//! эквалайзера, на углу кружок уведомления. Цветов три: чёрный, белый, оранжевый — и сама Капля. От жидкого стекла
//! только край: тонкая фаска ловит свет сверху слева и чуть-чуть снизу справа.
//! art <папка> <размер> [small] <рисунок Капли .raw>
//! Рисунок отдаёт сама программа: NIsland.exe --selftest icon <имя>
//! В мелком значке (до 64 точек) названия нет — его не прочитать, зато Капля крупнее.

use std::io::Write;

type C = [f32; 4]; // цвет, умноженный на прозрачность

const BLACK: [f32; 3] = [0.035, 0.035, 0.042];
const WHITE: [f32; 3] = [0.97, 0.97, 0.97];
const ORANGE: [f32; 3] = [1.0, 0.42, 0.12];
/// Середина острова по высоте.
const MID: f32 = -0.07;

// ---------------------------------------------------------------- Капля

/// Рисунок и где он стоит: `x` — середина, `foot` — низ лап, `k` — точек рисунка на единицу.
struct Hero { w: usize, px: Vec<C>, mid: f32, low: f32, k: f32, x: f32, foot: f32 }

impl Hero {
    /// `dense` — сколько проб приходится на единицу: лишняя подробность усредняется, иначе мелкий значок рябит.
    fn load(path: &str, x: f32, foot: f32, tall: f32, dense: f32) -> Hero {
        let raw = std::fs::read(path).expect("рисунок Капли");
        let mut w = ((raw.len() / 4) as f64).sqrt() as usize;
        let mut px: Vec<C> = raw.chunks(4).map(|p| { let a = p[3] as f32 / 255.0; [p[2] as f32 / 255.0 * a, p[1] as f32 / 255.0 * a, p[0] as f32 / 255.0 * a, a] }).collect();
        let solid = |x: usize, y: usize| px[y * w + x][3] > 0.5;
        let rows: Vec<usize> = (0..w).filter(|&y| (0..w).any(|x| solid(x, y))).collect();
        let cols: Vec<usize> = (0..w).filter(|&x| (0..w).any(|y| solid(x, y))).collect();
        let (mut low, mut mid) = (rows[rows.len() - 1] as f32 + 1.0, (cols[0] + cols[cols.len() - 1] + 1) as f32 / 2.0);
        let mut k = (low - rows[0] as f32) / tall;
        while k / dense > 1.5 {
            let h = w / 2;
            px = (0..h * h).map(|i| { let q = i / h * 2 * w + i % h * 2; std::array::from_fn(|j| (px[q][j] + px[q + 1][j] + px[q + w][j] + px[q + w + 1][j]) / 4.0) }).collect();
            (w, k, low, mid) = (h, k / 2.0, low / 2.0, mid / 2.0);
        }
        Hero { w, px, mid, low, k, x, foot }
    }
    fn at(&self, x: f32, y: f32) -> C {
        let (u, v) = (self.mid + (x - self.x) * self.k - 0.5, self.low - (y - self.foot) * self.k - 0.5);
        let edge = (self.w - 1) as f32;
        if u < 0.0 || v < 0.0 || u >= edge || v >= edge { return [0.0; 4] }
        let (q, a, b) = (v as usize * self.w + u as usize, u.fract(), v.fract());
        std::array::from_fn(|n| (self.px[q][n] * (1.0 - a) + self.px[q + 1][n] * a) * (1.0 - b) + (self.px[q + self.w][n] * (1.0 - a) + self.px[q + self.w + 1][n] * a) * b)
    }
}

// ---------------------------------------------------------------- название

/// Свои буквы: тяжёлые блоки, а просветы в них — маленькие островки. Верх у всех ровный: на нём стоит Капля.
#[derive(Clone, Copy)]
enum Cut { Add, Hole }
/// x, y, ширина, высота; радиусы углов: верх-лево, верх-право, низ-право, низ-лево.
type Block = (Cut, [f32; 4], [f32; 4]);
struct Name { glyphs: Vec<(f32, f32, bool, Vec<Block>)>, wide: f32 }

fn name() -> Name {
    use Cut::*;
    const T: f32 = 0.115; // просвет
    let hole = |x: f32, y: f32, w: f32, t: f32| -> Block { (Hole, [x, y, w, t], [w.min(t) / 2.0; 4]) };
    let n = || vec![(Add, [0.0, 0.0, 0.90, 1.0], [0.22, 0.07, 0.22, 0.07]), hole(0.285, -0.3, T, 0.94), hole(0.50, 0.36, T, 0.94)];
    let list: Vec<(f32, bool, Vec<Block>)> = vec![
        (0.90, false, n()),
        (0.34, true, vec![(Add, [0.0, 0.39, 0.34, 0.22], [0.11; 4])]),
        (0.30, false, vec![(Add, [0.0, 0.0, 0.30, 1.0], [0.07; 4])]),
        (0.76, false, vec![(Add, [0.0, 0.0, 0.76, 1.0], [0.26, 0.07, 0.26, 0.07]), hole(0.30, 0.625, 0.9, T), hole(-0.5, 0.26, 0.96, T)]),
        (0.62, false, vec![(Add, [0.0, 0.0, 0.30, 1.0], [0.07, 0.07, 0.0, 0.14]), (Add, [0.0, 0.0, 0.62, 0.28], [0.0, 0.07, 0.07, 0.14])]),
        (0.80, false, vec![(Add, [0.0, 0.0, 0.80, 1.0], [0.30, 0.30, 0.07, 0.07]), hole(0.40 - T / 2.0, -0.4, T, 0.66), hole(0.285, 0.575, 0.23, T)]),
        (0.90, false, n()),
        (0.80, false, vec![(Add, [0.0, 0.0, 0.80, 1.0], [0.07, 0.36, 0.36, 0.07]), hole(0.40 - T / 2.0, 0.285, T, 0.43)]),
    ];
    let (mut at, mut glyphs) = (0.0, Vec::new());
    for (w, dash, b) in list { glyphs.push((at, w, dash, b)); at += w + 0.085; }
    Name { glyphs, wide: at - 0.085 }
}

fn block(x: f32, y: f32, b: &[f32; 4], r: &[f32; 4]) -> f32 {
    let (hx, hy) = (b[2] / 2.0, b[3] / 2.0);
    let (x, y) = (x - b[0] - hx, y - b[1] - hy);
    let r = match (x < 0.0, y > 0.0) { (true, true) => r[0], (false, true) => r[1], (false, false) => r[2], (true, false) => r[3] };
    let (a, c) = (x.abs() - hx + r, y.abs() - hy + r);
    (a.max(0.0).powi(2) + c.max(0.0).powi(2)).sqrt() + a.max(c).min(0.0) - r
}

/// Цвет буквы в точке (высота букв — единица) или ничего. `full` — вместе с просветами.
fn letter(x: f32, y: f32, n: &Name, full: bool) -> Option<[f32; 3]> {
    let (at, _, dash, list) = n.glyphs.iter().find(|g| x >= g.0 && x <= g.0 + g.1)?;
    let d = list.iter().fold(9.0f32, |d, (c, b, r)| { let k = block(x - at, y, b, r); match c { Cut::Add => d.min(k), Cut::Hole if full => d, Cut::Hole => d.max(-k) } });
    (d < 0.0).then_some(if *dash { ORANGE } else { WHITE })
}

// ---------------------------------------------------------------- картинка

/// Колокольчик на кружке: купол, поля и язычок.
fn bell(x: f32, y: f32) -> bool {
    let dome = y > 0.035 && x * x + (y - 0.035).powi(2) < 0.066f32.powi(2);
    let t = ((0.035 - y) / 0.095).clamp(0.0, 1.0);
    let body = y <= 0.035 && y > -0.060 && x.abs() < 0.066 + 0.030 * t * t * (3.0 - 2.0 * t);
    let brim = ((x.abs() - 0.092).max(0.0).powi(2) + (y + 0.060).powi(2)).sqrt() < 0.0155;
    let tongue = y < -0.090 && x * x + (y + 0.090).powi(2) < 0.033f32.powi(2);
    dome || body || brim || tongue
}

struct Scene { small: bool, hero: Hero, name: Name }

/// Расстояние до края острова: углы мягкие, как у системных окон.
fn island(x: f32, y: f32, s: &Scene) -> f32 {
    let (hx, hy, r) = if s.small { (0.985, 0.70, 0.60) } else { (0.97, 0.665, 0.52) };
    let (a, c) = (x.abs() - hx + r, (y - MID).abs() - hy + r);
    let p = 2.35f32;
    (a.max(0.0).powf(p) + c.max(0.0).powf(p)).powf(1.0 / p) + a.max(c).min(0.0) - r
}

/// Свет на стеклянной фаске шириной `w`: `d` — глубина от края, `n` — куда смотрит край.
fn bevel(d: f32, w: f32, n: [f32; 2]) -> f32 {
    let t = (d / w).clamp(0.0, 1.0);
    let key = n[0] * -0.55 + n[1] * 0.835;
    // узкая яркая нитка у самого края и мягкий спад внутрь; снизу справа — слабый ответный блик
    let line = (-((t - 0.16) / 0.13).powi(2)).exp();
    let soft = (1.0 - t).powi(2);
    key.max(0.0).powf(1.4) * (0.62 * line + 0.20 * soft) + (-key).max(0.0).powi(3) * (0.34 * line + 0.10 * soft) + 0.10 * line
}
fn glow(c: [f32; 3], k: f32) -> [f32; 3] { c.map(|v| v + (1.0 - v) * k) }

fn color(x: f32, y: f32, s: &Scene) -> Option<[f32; 3]> {
    // уведомление: кружок сидит в вырезе на углу
    let (bx, by, br, gap) = if s.small { (0.72, 0.545, 0.265, 0.075) } else { (0.755, 0.555, 0.215, 0.045) };
    let far = ((x - bx).powi(2) + (y - by).powi(2)).sqrt();
    if far < br {
        if !s.small && bell((x - bx) * 0.98, (y - by) * 0.98 + 0.012) { return Some(WHITE) }
        let n = [(x - bx) / far.max(1e-4), (y - by) / far.max(1e-4)];
        let low = 1.0 - 0.13 * ((by - y) / br * 0.5 + 0.5);
        return Some(glow(ORANGE.map(|v| v * low), bevel(br - far, if s.small { 0.09 } else { 0.055 }, n) * 0.75))
    }
    if far < br + gap { return None }
    let d = island(x, y, s);
    if d > 0.0 { return None }
    let e = 0.004;
    let g = [island(x + e, y, s) - island(x - e, y, s), island(x, y + e, s) - island(x, y - e, s)];
    let len = (g[0] * g[0] + g[1] * g[1]).sqrt().max(1e-6);
    // сверху чёрное чуть светлее: остров выпуклый, а не вырезан из бумаги
    let mut c = glow(BLACK, 0.085 * ((y - MID) / 0.67).clamp(0.0, 1.0).powi(2));
    c = glow(c, bevel(-d, if s.small { 0.085 } else { 0.050 }, [g[0] / len, g[1] / len]));
    if s.small {
        let list = [(0.365, 0.15), (0.555, 0.29), (0.745, 0.17)];
        if list.iter().any(|&(at, h)| (x - at).powi(2) + ((y + 0.16).abs() - (h - 0.062)).max(0.0).powi(2) < 0.062f32.powi(2)) { c = WHITE }
    } else {
        let list = [(0.173, 0.085), (0.313, 0.205), (0.453, 0.130), (0.593, 0.175), (0.733, 0.080)];
        if list.iter().any(|&(at, h)| (x - at).powi(2) + ((y - 0.045).abs() - (h - 0.042)).max(0.0).powi(2) < 0.042f32.powi(2)) { c = WHITE }
        let k = s.name.wide / WIDE;
        let at = |up: f32| letter(x * k + s.name.wide / 2.0, (y - up - LINE) * k, &s.name, false);
        // тень от лап: на верхней грани букв густая, на лицевой едва заметна
        let top = LINE + 1.0 / k + DEEP * 0.45;
        let shade = [-0.165, 0.150].iter().map(|q| (-((x - s.hero.x - q) / 0.135).powi(2) - ((y - top) / 0.048).powi(2)).exp()).fold(0.0, f32::max);
        if let Some(ink) = at(0.0) {
            let lift = ((y - LINE) * k).clamp(0.0, 1.0);
            c = ink.map(|v| v * (0.90 + 0.10 * lift) * (1.0 - 0.22 * shade));
        } else if letter(x * k + s.name.wide / 2.0, (y - LINE) * k, &s.name, true).is_some() {
            // просветы оставляем чёрными: серая глубина в них мешала читать
        } else if let Some(ink) = (1..=16).find_map(|i| at(DEEP * i as f32 / 16.0)) {
            c = ink.map(|v| v * 0.43 * (1.0 - 0.80 * shade));
        }
    }
    let h = s.hero.at(x, y);
    Some(std::array::from_fn(|i| h[i] + c[i] * (1.0 - h[3])))
}
/// Строка, на которой стоят буквы.
const LINE: f32 = -0.620;
/// Толщина букв: на столько видна их верхняя грань.
const DEEP: f32 = 0.042;
/// Ширина названия.
const WIDE: f32 = 1.55;

fn main() {
    let a: Vec<String> = std::env::args().collect();
    let size: usize = a[2].parse().unwrap();
    let small = a[3] == "small";
    let ss = if size >= 512 { 5 } else if size >= 128 { 8 } else { 14 };
    let dense = (size * ss) as f32 / 2.0;
    let name = name();
    let top = LINE + WIDE / name.wide;
    let hero = a.last().unwrap();
    // в мелком значке Капля по пояс: крупнее лицо, и нижний край острова её подрезает
    let hero = if small { Hero::load(hero, -0.31, -0.85, 1.24, dense) } else { Hero::load(hero, -0.455, top + 0.012, 0.83, dense) };
    let s = Scene { small, hero, name };
    let mut img = vec![0u8; size * size * 4];
    for (i, px) in img.chunks_mut(4).enumerate() {
        let (mut sum, mut hit) = ([0.0f32; 3], 0.0f32);
        for k in 0..ss * ss {
            let at = |n: usize, m: usize| (n as f32 + (m as f32 + 0.5) / ss as f32) / size as f32 * 2.0 - 1.0;
            // середина рисунка вместе с кружком чуть выше середины острова
            if let Some(c) = color(at(i % size, k % ss), -at(i / size, k / ss) + 0.02, &s) { for j in 0..3 { sum[j] += c[j] } hit += 1.0; }
        }
        if hit > 0.0 { for j in 0..3 { px[j] = (sum[j] / hit * 255.0 + 0.5) as u8; } }
        px[3] = (hit / (ss * ss) as f32 * 255.0 + 0.5) as u8;
    }
    png(&format!("{}/icon{}-{}.png", a[1], if small { "-s" } else { "" }, size), size as u32, &img);
}

/// PNG без сжатия — чтобы не тянуть библиотеки; ужимает его потом сборщик значка.
fn png(path: &str, n: u32, rgba: &[u8]) {
    let table: Vec<u32> = (0..256u32).map(|i| (0..8).fold(i, |c, _| if c & 1 == 1 { 0xEDB8_8320 ^ (c >> 1) } else { c >> 1 })).collect();
    let mut raw = Vec::new();
    for row in rgba.chunks(n as usize * 4) { raw.push(0); raw.extend_from_slice(row); }
    let mut z = vec![0x78, 0x01];
    let parts: Vec<&[u8]> = raw.chunks(65535).collect();
    for (i, p) in parts.iter().enumerate() {
        z.push((i + 1 == parts.len()) as u8);
        z.extend_from_slice(&(p.len() as u16).to_le_bytes());
        z.extend_from_slice(&(!(p.len() as u16)).to_le_bytes());
        z.extend_from_slice(p);
    }
    let (a, b) = raw.iter().fold((1u32, 0u32), |(a, b), &x| { let a = (a + x as u32) % 65521; (a, (b + a) % 65521) });
    z.extend_from_slice(&(b << 16 | a).to_be_bytes());
    let mut f = std::fs::File::create(path).unwrap();
    f.write_all(b"\x89PNG\r\n\x1a\n").unwrap();
    let mut chunk = |kind: &[u8], data: &[u8]| {
        let mut c = kind.to_vec();
        c.extend_from_slice(data);
        let crc = !c.iter().fold(!0u32, |c, &x| table[((c ^ x as u32) & 255) as usize] ^ (c >> 8));
        f.write_all(&(data.len() as u32).to_be_bytes()).unwrap();
        f.write_all(&c).unwrap();
        f.write_all(&crc.to_be_bytes()).unwrap();
    };
    chunk(b"IHDR", &[&n.to_be_bytes()[..], &n.to_be_bytes()[..], &[8, 6, 0, 0, 0]].concat());
    chunk(b"IDAT", &z);
    chunk(b"IEND", &[]);
}
