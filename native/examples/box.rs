//! Компьютер с Linux из командной строки: сборка образа и проверки. Идёт той же дверью, что и приложение.
//! box <папка> <диск> [setup] [mb=256] [nap] [put=файл] -- <сценарий или @файл>
use nisland_core::r#box::{disk, host::Host, mux::*};
use std::collections::HashMap;
use std::io::{Read, Write};
use std::net::TcpStream;
use std::sync::{Arc, Mutex, mpsc};
use std::time::{Duration, Instant};

type Nets = Arc<Mutex<HashMap<u32, mpsc::Sender<Vec<u8>>>>>;

fn main() {
    let a: Vec<String> = std::env::args().skip(1).collect();
    let cut = a.iter().position(|x| x == "--").unwrap_or(a.len());
    let has = |w: &str| a[..cut].iter().any(|x| x == w); let val = |w: &str| a[..cut].iter().find_map(|x| x.strip_prefix(w)).map(String::from);
    let mb = val("mb=").and_then(|x| x.parse().ok()).unwrap_or(256);
    let script = a.get(cut + 1).cloned().unwrap_or_default();
    let script = script.strip_prefix('@').map(|p| std::fs::read_to_string(p).unwrap()).unwrap_or(script);
    let kernel = std::fs::read(format!("{}/kernel", a[0])).unwrap();
    let rd = std::fs::read(format!("{}/{}", a[0], if has("setup") { "setup" } else { "start" })).unwrap();
    let t0 = Instant::now();
    let disk = Arc::new(disk::Disk::open(val("base=").as_ref().map(|b| b.as_ref()), a[1].as_ref(), 4096 << 20).expect("диск занят"));
    let on = |nap: Option<&[u8]>| Arc::<Host>::from(Host::start(mb, &kernel, &rd, disk.clone(), nap, 0x1234_5678_9ABC, has("setup")).expect("не включился"));
    let mut h = on(None); let mut code = -1;
    while !matches!(h.next(Duration::from_secs(1)), Some((OPEN, 0, _) | (0, ..))) {}
    eprintln!("[связь через {} мс, команд {:.0} млн]", t0.elapsed().as_millis(), h.stat()[0] as f64 / 1e6); std::io::stderr().write_all(&h.log()).unwrap();
    let mut id = 1000;
    for turn in 0..if has("nap") { 2 } else { 1 } {
        if turn == 1 {
            let t = Instant::now(); ask(&h, id, "nap", &[]); id += 2;
            let b = h.stop(true).expect("сон"); drop(h); let t1 = t.elapsed(); let t = Instant::now(); let n = b.len();
            h = on(Some(&b)); eprintln!("[сон {} мс, {:.1} МБ; проснулся за {} мс]", t1.as_millis(), n as f64 / 1e6, t.elapsed().as_millis());
        }
        let ms = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_millis();
        ask(&h, id, &format!("wake\n{ms}\nseed{ms}"), &[]);
        if let Some(p) = val("put=") { let c = ask(&h, id + 2, "put\n/tmp/file\nx", &std::fs::read(p).unwrap()); if c != 0 { eprintln!("[файл не записан]"); } }
        code = ask(&h, id + 4, "run\n3000\n/", script.as_bytes()); id += 6;
        eprintln!("[готово: код {code}, {} мс]", t0.elapsed().as_millis());
    }
    ask(&h, id, "off", &[]);
    h.stop(false); std::io::stderr().write_all(&h.log()).unwrap();
    let s = h.stat(); eprintln!("[команд {:.0} млн за {:.0} мс работы = {:.0} млн/с, всего {} мс, диск {}]", s[0] as f64 / 1e6, s[1] as f64 / 1e3, s[0] as f64 / s[1] as f64, t0.elapsed().as_millis(), s[2]);
    std::process::exit(code);
}

fn ask(h: &Arc<Host>, id: u32, head: &str, body: &[u8]) -> i32 {
    h.open(id, head.as_bytes());
    let (g, b) = (h.clone(), body.to_vec()); std::thread::spawn(move || { if !b.is_empty() { g.send(id, &b); } g.send(id, &[]); });
    let nets: Nets = Default::default(); let mut code = -1;
    loop {
        match h.next(Duration::from_millis(200)) {
            None => {}
            Some((0, ..)) => return code,
            Some((OPEN, n, _)) => { let (tx, rx) = mpsc::channel(); nets.lock().unwrap().insert(n, tx); let g = h.clone(); std::thread::spawn(move || net(n, rx, &g)); }
            Some((DATA, n, d)) if n == id => { h.ate(id, d.len() as u32); match d.first() { Some(1 | 4) => std::io::stdout().write_all(&d[1..]).unwrap(), Some(2) => std::io::stderr().write_all(&d[1..]).unwrap(), Some(3) => code = i32::from_le_bytes([d[1], d[2], d[3], d[4]]), _ => {} } }
            Some((DATA, n, d)) => if let Some(t) = nets.lock().unwrap().get(&n) { let _ = t.send(d); },
            Some((CLOSE, n, _)) if n == id => return code,
            Some((CLOSE, n, _)) => { nets.lock().unwrap().remove(&n); }
            _ => {}
        }
    }
}

fn net(id: u32, rx: mpsc::Receiver<Vec<u8>>, h: &Host) {
    let mut head = Vec::new();
    let end = loop { let Ok(b) = rx.recv() else { return }; h.ate(id, b.len() as u32); if b.is_empty() { return; } head.extend(b); if let Some(p) = head.windows(4).position(|w| w == b"\r\n\r\n") { break p + 4; } };
    let text = String::from_utf8_lossy(&head[..end]).into_owned(); let mut w = text.split(' ');
    let (verb, url) = (w.next().unwrap_or(""), w.next().unwrap_or(""));
    let (to, first) = if verb == "CONNECT" { (url.to_string(), None) } else {
        let u = url.trim_start_matches("http://"); let (n, p) = u.split_at(u.find('/').unwrap_or(u.len()));
        (if n.contains(':') { n.into() } else { format!("{n}:80") }, Some([format!("{verb} {} ", if p.is_empty() { "/" } else { p }).as_bytes(), &head[verb.len() + url.len() + 2..]].concat()))
    };
    let Ok(mut s) = TcpStream::connect(&to) else { h.send(id, b"HTTP/1.1 502 Bad Gateway\r\n\r\n"); h.close(id); return };
    match first { Some(b) => s.write_all(&b).unwrap(), None => { h.send(id, b"HTTP/1.1 200 OK\r\n\r\n"); s.write_all(&head[end..]).unwrap(); } }
    std::thread::scope(|sc| {
        let mut from = s.try_clone().unwrap();
        sc.spawn(move || { let mut b = vec![0; PIECE]; while let Ok(n) = from.read(&mut b) { if n == 0 || !h.send(id, &b[..n]) { break; } } h.send(id, &[]); });
        while let Ok(b) = rx.recv() { if b.is_empty() { let _ = s.shutdown(std::net::Shutdown::Write); continue; } h.ate(id, b.len() as u32); if s.write_all(&b).is_err() { break; } }
        let _ = s.shutdown(std::net::Shutdown::Both);
    });
}
