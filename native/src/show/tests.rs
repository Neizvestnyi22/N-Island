use super::*;

fn cue(kind: i32, f: i32, loud: bool) -> Cue {
    let beat = loud && f % 14 == 0;
    Cue { kind, beat: beat as i32, own: (kind % 2 == 0) as i32, trail: 50, time: f as f32 / 45.0 + 3.0, dt: 1.0 / 45.0, level: if loud { 0.45 } else { 0.0 }, since: if loud { (f % 14) as f32 / 45.0 } else { 9.0 }, density: 1.0, punch: 1.0, glow: 0.4, pad: 0.0 }
}

pub fn run(s: &mut Show, kind: i32, w: usize, h: usize, frames: i32, loud: bool) -> Vec<u32> {
    let lut: Vec<u32> = (0..256u32).map(|i| (80 + i * 175 / 255) << 16 | (40 + i / 2) << 8 | (255 - i / 3)).collect();
    let mut px = vec![0; w * h];
    for f in 0..frames {
        let t = f as f32 / 45.0;
        let kick = if loud { (-((f % 14) as f32) * 0.25).exp() } else { 0.0 };
        let bands: Vec<f32> = (0..64).map(|i| { let u = i as f32 / 64.0; if loud { (if u < 0.2 { 0.35 + 0.55 * kick } else { 0.62 - u * 0.4 }) * (0.65 + 0.35 * (t * 5.0 + i as f32 * 0.4).sin()) } else { 0.0 } }).collect();
        let peaks: Vec<f32> = bands.iter().map(|b| if loud { b + 0.08 } else { 0.0 }).collect();
        let wave: Vec<f32> = (0..512).map(|i| if loud { (0.3 + 0.3 * kick) * (i as f32 * 0.11 + t * 9.0).sin() + 0.12 * (i as f32 * 0.37).sin() } else { 0.0 }).collect();
        assert!(s.frame(&mut px, w, h, &cue(kind, f, loud), &bands, &peaks, &wave, &lut));
    }
    px
}

/// Все сцены: цвет не ярче своей прозрачности, картинка не пустая и громкая не равна тихой.
#[test]
fn every_scene_is_valid_and_hears_music() {
    // четыре потока: сцен больше сотни
    std::thread::scope(|t| for part in 0..4 { t.spawn(move || for kind in (part..SCENES.len() as i32).step_by(4) {
        let name = SCENES[kind as usize].0;
        let (quiet, loud) = (run(&mut Show::new(1), kind, 240, 134, 45, false), run(&mut Show::new(1), kind, 240, 134, 45, true));
        for p in &loud {
            let a = p >> 24;
            assert!((p >> 16 & 255) <= a && (p >> 8 & 255) <= a && (p & 255) <= a, "{name}: {p:08X}");
        }
        let sum = |f: &[u32]| f.iter().map(|p| (p >> 16 & 255) as u64 + (p >> 8 & 255) as u64 + (p & 255) as u64).sum::<u64>();
        assert!(sum(&loud) > 240 * 134 * 5, "{name}: темно ({})", sum(&loud) / (240 * 134));
        let diff: u64 = quiet.iter().zip(&loud).map(|(a, b)| (0..3).map(|n| (a >> (n * 8) & 255).abs_diff(b >> (n * 8) & 255) as u64).sum::<u64>()).sum();
        // у приборов корпус светлый всегда: двигается только стрелка
        assert!(diff * 100 / sum(&loud).max(sum(&quiet)) > if name == "vu" { 3 } else { 12 }, "{name}: звук почти не влияет");
    }); });

}

/// Узкие, высокие и маленькие окна, большая плотность и рывки времени ничего не ломают; сцены меняются на ходу.
#[test]
fn odd_sizes_and_switching() {
    let mut s = Show::new(3);
    for (w, h) in [(16, 12), (33, 25), (301, 40), (57, 301)] {
        for kind in 0..SCENES.len() as i32 { run(&mut s, kind, w, h, 4, true); }
    }
    let zero = vec![0.0; 512];
    let (lut, mut px) = (vec![0; 256], vec![0; 120 * 80]);
    for kind in 0..SCENES.len() as i32 {
        for (dt, density, trail) in [(0.0, 3.0, 100), (5.0, 0.3, 0)] {
            assert!(s.frame(&mut px, 120, 80, &Cue { dt, density, trail, punch: 2.0, ..cue(kind, 0, true) }, &zero[..64], &zero[..64], &zero, &lut));
        }
    }
    assert!(!s.frame(&mut px, 120, 80, &cue(SCENES.len() as i32, 0, true), &zero[..64], &zero[..64], &zero, &lut));
}

#[test]
fn names_are_unique() {
    for (i, s) in SCENES.iter().enumerate() { assert_eq!(find(s.0.as_bytes()), i as i32, "{}", s.0); }
    assert_eq!(find(b"nope"), -1);
}

/// Лист со всеми сценами: `SHOW_SHEET=папка cargo test show::tests::sheet -- --ignored`.
#[test]
#[ignore]
fn sheet() {
    let dir = std::env::var("SHOW_SHEET").unwrap();
    let only = std::env::var("SHOW_ONLY").unwrap_or_default();
    let (w, h) = (480, 270);
    let mut report = String::new();
    for kind in 0..SCENES.len() as i32 {
        let name = SCENES[kind as usize].0;
        if !only.is_empty() && !only.split(',').any(|o| o == name) { continue; }
        let mut s = Show::new(5);
        let t = std::time::Instant::now();
        let px = run(&mut s, kind, w, h, 88, true);
        report += &format!("{name} {:.2}\n", t.elapsed().as_secs_f64() * 1000.0 / 88.0);
        let mut out = format!("P6 {w} {h} 255\n").into_bytes();
        for p in px { out.extend([(p >> 16) as u8, (p >> 8) as u8, p as u8]); }
        std::fs::write(format!("{dir}/{kind:03}-{name}.ppm"), out).unwrap();
    }
    std::fs::write(format!("{dir}/time.txt"), report).unwrap();
}

/// Время кадра 800×450: рисунок и финал отдельно. `SHOW_SHEET=папка cargo test show::tests::speed -- --ignored`.
#[test]
#[ignore]
fn speed() {
    let dir = std::env::var("SHOW_SHEET").unwrap();
    let mut report = String::new();
    for kind in 0..SCENES.len() as i32 {
        let mut s = Show::new(5);
        run(&mut s, kind, 800, 450, 20, true);
        let t = std::time::Instant::now();
        run(&mut s, kind, 800, 450, 30, true);
        let all = t.elapsed().as_secs_f64() * 1000.0 / 30.0;
        let mut out = vec![0; 800 * 450];
        let t = std::time::Instant::now();
        for _ in 0..10 { s.g.finish(&mut out, 0.4); }
        report += &format!("{:<14} {all:6.2} {:6.2}\n", SCENES[kind as usize].0, t.elapsed().as_secs_f64() * 100.0);
    }
    std::fs::write(format!("{dir}/speed.txt"), report).unwrap();
}

#[test]
#[ignore]
fn parts() {
    let mut s = Show::new(5);
    run(&mut s, find(b"aurora"), 800, 450, 5, true);
    let mut out = vec![0; 800 * 450];
    let time = |name: &str, f: &mut dyn FnMut()| { let t = std::time::Instant::now(); for _ in 0..60 { f(); } println!("{name} {:.2} ms", t.elapsed().as_secs_f64() * 1000.0 / 60.0); };
    for _ in 0..2 {
        time("empty crew", &mut || super::crew::each(8, |_| {}));
        time("finish", &mut || s.g.finish(&mut out, 0.4));
        time("finish no glow", &mut || s.g.finish(&mut out, 0.0));
        time("fade", &mut || s.g.fade(0.9));
        time("one core", &mut || { let mut n = 0.0f32; for i in 0..3_000_000 { n = n * 0.999 + i as f32; } std::hint::black_box(n); });
    }
}
