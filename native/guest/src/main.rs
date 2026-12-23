//! Первая программа внутри компьютера: подключает диск, держит связь с приложением и выполняет его просьбы.
//! Сети у компьютера нет. Программы ходят в интернет через посредника на 127.0.0.1, а тот отдаёт всё приложению — пускать или нет, решает оно.

#[path = "../../src/box/mux.rs"]
mod mux;

use mux::*;
use std::collections::HashMap;
use std::ffi::{CString, c_char, c_int, c_ulong, c_void};
use std::fs::{self, File};
use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
use std::os::fd::{AsRawFd};
use std::os::unix::process::CommandExt;
use std::process::{Command, Stdio};
use std::sync::atomic::{AtomicU32, Ordering::Relaxed};
use std::sync::mpsc::{Receiver, Sender, channel};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

#[repr(C)] struct Timespec { sec: i64, nsec: i64 }
unsafe extern "C" {
    fn mount(src: *const c_char, to: *const c_char, kind: *const c_char, flags: c_ulong, data: *const c_void) -> c_int;
    fn syscall(n: i64, ...) -> i64;
    fn reboot(cmd: c_int) -> c_int; fn sync(); fn setsid() -> c_int; fn kill(pid: c_int, sig: c_int) -> c_int; fn waitpid(pid: c_int, st: *mut c_int, opt: c_int) -> c_int;
    fn chroot(p: *const c_char) -> c_int; fn sethostname(p: *const c_char, n: usize) -> c_int;
    fn isatty(fd: c_int) -> c_int; fn clock_settime(id: c_int, t: *const Timespec) -> c_int;
}
fn c(s: &str) -> CString { CString::new(s).unwrap() }
fn fix(src: &str, to: &str, kind: &str, flags: c_ulong, data: &str) -> bool { let _ = fs::create_dir_all(to); unsafe { mount(c(src).as_ptr(), c(to).as_ptr(), c(kind).as_ptr(), flags, c(data).as_ptr() as _) == 0 } }
fn say(s: &str) { if let Ok(mut f) = File::options().write(true).open("/dev/kmsg") { let _ = f.write_all(format!("<5>nibox: {s}\n").as_bytes()); } else { eprintln!("nibox: {s}"); } }

/// python3 внутри — это тоже мы: просим копию прогретого Python (warm.py). Нет его или просьба необычная — запускаем настоящий.
fn python() {
    use std::os::unix::{ffi::OsStrExt, net::UnixStream};
    let args: Vec<_> = std::env::args_os().collect();
    let plain = match args.get(1).map(|a| a.as_bytes()) { None => (unsafe { isatty(0) }) == 0, Some(b"-c") => args.len() > 2, Some(b"-") => true, Some(a) => a.first() != Some(&b'-') && a.ends_with(b".py") };
    let ask = || -> std::io::Result<i32> {
        let mut s = UnixStream::connect("/run/python")?;
        let mut b = vec![0u8; 4]; b.extend(std::env::current_dir()?.as_os_str().as_bytes()); b.push(0);
        // пустая строка разделила бы список раньше времени: такие просьбы — настоящему Python
        for a in &args { if a.is_empty() { return Err(std::io::ErrorKind::InvalidInput.into()); } b.push(0); b.extend(a.as_bytes()); }
        b.push(0);
        for (k, v) in std::env::vars_os() { b.push(0); b.extend(k.as_bytes()); b.push(b'='); b.extend(v.as_bytes()); }
        let n = (b.len() - 4) as u32; b[..4].copy_from_slice(&n.to_le_bytes());
        // вместе с первыми байтами передаём свои ввод и вывод
        #[repr(C)] struct Vec1 { p: *const u8, n: usize } #[repr(C)] struct Ctl { len: usize, level: c_int, kind: c_int, fds: [c_int; 4] }
        #[repr(C)] struct Msg { name: *const c_void, nl: u32, iov: *const Vec1, n: usize, ctl: *const Ctl, cl: usize, flags: c_int }
        let (iov, ctl) = (Vec1 { p: b.as_ptr(), n: b.len() }, Ctl { len: 28, level: 1, kind: 1, fds: [0, 1, 2, 0] });
        let m = Msg { name: std::ptr::null(), nl: 0, iov: &iov, n: 1, ctl: &ctl, cl: 32, flags: 0 };
        let sent = unsafe { syscall(211, s.as_raw_fd(), &m as *const Msg, 0) }; if sent <= 0 { return Err(std::io::Error::last_os_error()); }
        s.write_all(&b[sent as usize..])?;
        let mut k = [0]; s.read_exact(&mut k)?;
        // с этого места просьба уже выполняется: второй раз её запускать нельзя
        let mut code = [0; 4]; Ok(match s.read_exact(&mut code) { Ok(()) => i32::from_le_bytes(code), Err(_) => 1 })
    };
    if plain && let Ok(code) = ask() { std::process::exit(if code < 0 { 128 - code } else { code }); }
    let e = Command::new("/usr/bin/python3").args(&args[1..]).exec(); eprintln!("python3: {e}"); std::process::exit(127);
}

fn main() {
    if std::env::args_os().next().is_some_and(|a| a.to_string_lossy().rsplit('/').next().unwrap_or("").starts_with("python")) { return python(); }
    if std::env::args().nth(1).as_deref() == Some("serve") { return serve(); }
    fix("dev", "/dev", "devtmpfs", 0, ""); fix("proc", "/proc", "proc", 0, ""); fix("sys", "/sys", "sysfs", 0, "");
    // первые три открытых файла — консоль
    if let Ok(f) = File::options().read(true).write(true).open("/dev/hvc0").or_else(|_| File::options().read(true).write(true).open("/dev/console")) { for n in 0..3 { unsafe { syscall(24, f.as_raw_fd(), n, 0) }; } std::mem::forget(f); }
    let list = fs::read_to_string("/m/list").unwrap_or_default();
    for m in list.lines() {
        let Ok(b) = fs::read(format!("/m/{m}")) else { say(&format!("нет модуля {m}")); continue };
        if unsafe { syscall(105, b.as_ptr(), b.len(), c("").as_ptr()) } != 0 { say(&format!("модуль {m}: {}", std::io::Error::last_os_error())); }
    }
    let args = fs::read_to_string("/proc/cmdline").unwrap_or_default();
    let setup = args.split_whitespace().any(|a| a == "nibox.setup");
    if !setup {
        for _ in 0..200 { if fs::metadata("/dev/vda").is_ok() { break; } std::thread::sleep(Duration::from_millis(10)); }
        if !fix("/dev/vda", "/disk", "ext4", 1024, "") { say(&format!("диск не открылся: {}", std::io::Error::last_os_error())); off(); }
        // программа нужна и на новом месте: оттуда она запустит сама себя
        if fs::read("/init").ok() != fs::read("/disk/sbin/nibox").ok() { let _ = fs::copy("/init", "/disk/sbin/nibox"); }
        for d in ["dev", "proc", "sys"] { let _ = fs::create_dir_all(format!("/disk/{d}")); unsafe { mount(c(&format!("/{d}")).as_ptr(), c(&format!("/disk/{d}")).as_ptr(), std::ptr::null(), 8192, std::ptr::null()); } }
        let _ = fs::remove_dir_all("/m");
        unsafe { std::env::set_current_dir("/disk").unwrap(); mount(c(".").as_ptr(), c("/").as_ptr(), std::ptr::null(), 8192, std::ptr::null()); chroot(c(".").as_ptr()); }
        let _ = std::env::set_current_dir("/");
    }
    fix("devpts", "/dev/pts", "devpts", 0, "mode=620,ptmxmode=666"); fix("shm", "/dev/shm", "tmpfs", 0, ""); fix("tmp", "/tmp", "tmpfs", 0, "size=50%"); fix("run", "/run", "tmpfs", 0, "");
    unsafe { sethostname(c("nisland").as_ptr(), 7); }
    // этот процесс только подбирает осиротевших, работает другой
    let me = if setup { "/init" } else { "/sbin/nibox" };
    let child = match Command::new(me).arg("serve").spawn() { Ok(k) => k.id() as c_int, Err(e) => { say(&format!("связь: {e}")); off() } };
    loop { let mut st = 0; let p = unsafe { waitpid(-1, &mut st, 0) }; if p == child { say("связь оборвалась"); off(); } if p < 0 { std::thread::sleep(Duration::from_millis(50)); } }
}

fn off() -> ! { unsafe { sync(); reboot(0x4321_FEDC); } loop { std::thread::sleep(Duration::from_secs(1)); } }

// ---- провод

struct Line { out: Mutex<File>, all: Mutex<HashMap<u32, Side>>, room: Condvar, next: AtomicU32 }
struct Side { to: Sender<Option<Vec<u8>>>, left: usize }
#[derive(Clone)]
struct Way { line: Arc<Line>, id: u32 }

impl Line {
    fn write(&self, kind: u8, id: u32, b: &[u8]) { let mut v = Vec::with_capacity(HEAD + b.len()); frame(&mut v, kind, id, b); let _ = self.out.lock().unwrap().write_all(&v); }
    fn add(self: &Arc<Self>, id: u32) -> (Way, Receiver<Option<Vec<u8>>>) { let (tx, rx) = channel(); self.all.lock().unwrap().insert(id, Side { to: tx, left: WINDOW }); (Way { line: self.clone(), id }, rx) }
}
impl Way {
    /// Отправить; ждёт, пока на той стороне освободится место. false — поток закрыт.
    fn send(&self, mut b: &[u8]) -> bool {
        while !b.is_empty() {
            let n = {
                let mut all = self.line.all.lock().unwrap();
                loop {
                    match all.get_mut(&self.id) { None => return false, Some(s) if s.left > 0 => { let n = b.len().min(PIECE).min(s.left); s.left -= n; break n; } _ => all = self.line.room.wait(all).unwrap() }
                }
            };
            self.line.write(DATA, self.id, &b[..n]); b = &b[n..];
        }
        true
    }
    fn tag(&self, t: u8, b: &[u8]) -> bool { for p in b.chunks(PIECE - 1) { let mut v = vec![t]; v.extend(p); if !self.send(&v) { return false; } } true }
    fn end(&self, code: i32) { let mut v = vec![3]; v.extend(code.to_le_bytes()); self.send(&v); self.close(); }
    fn eof(&self) { self.line.write(DATA, self.id, &[]); }
    fn ate(&self, n: usize) { self.line.write(ROOM, self.id, &(n as u32).to_le_bytes()); }
    fn close(&self) { if self.line.all.lock().unwrap().remove(&self.id).is_some() { self.line.write(CLOSE, self.id, &[]); } self.line.room.notify_all(); }
}

fn serve() {
    let port = loop {
        if let Some(n) = fs::read_dir("/sys/class/virtio-ports").ok().and_then(|mut d| d.next()).and_then(|e| e.ok()) && let Ok(f) = File::options().read(true).write(true).open(format!("/dev/{}", n.file_name().to_string_lossy())) { break f; }
        std::thread::sleep(Duration::from_millis(5));
    };
    let line = Arc::new(Line { out: Mutex::new(port.try_clone().unwrap()), all: Default::default(), room: Condvar::new(), next: AtomicU32::new(1) });
    let _ = Command::new("/sbin/ip").args(["link", "set", "lo", "up"]).status();
    { let l = line.clone(); std::thread::spawn(move || proxy(l)); }
    line.write(OPEN, 0, b"hello");
    if fs::metadata("/usr/lib/nibox/warm.py").is_ok() { let _ = Command::new("/bin/nice").args(["-n", "19", "/usr/bin/python3", "/usr/lib/nibox/warm.py"]).env_clear().envs(ENV).stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::null()).spawn(); }
    let (mut input, mut r, mut b) = (port, Reader::default(), vec![0u8; 64 * 1024]);
    loop {
        let n = match input.read(&mut b) { Ok(0) => { std::thread::sleep(Duration::from_millis(20)); continue } Ok(n) => n, Err(_) => { std::thread::sleep(Duration::from_millis(20)); continue } };
        r.push(&b[..n]);
        loop {
            match r.next() {
                Err(()) => { say("канал: непонятный кадр"); std::process::exit(1) }
                Ok(None) => break,
                Ok(Some((OPEN, id, head))) => { let (w, rx) = line.add(id); let head = String::from_utf8_lossy(&head).into_owned(); std::thread::spawn(move || { let mut p = head.split('\n'); act(p.next().unwrap_or(""), &p.collect::<Vec<_>>(), w, rx); }); }
                Ok(Some((DATA, id, d))) => if let Some(s) = line.all.lock().unwrap().get(&id) { let _ = s.to.send(if d.is_empty() { None } else { Some(d) }); },
                Ok(Some((ROOM, id, d))) => { if d.len() == 4 && let Some(s) = line.all.lock().unwrap().get_mut(&id) { s.left += u32::from_le_bytes([d[0], d[1], d[2], d[3]]) as usize; } line.room.notify_all(); }
                Ok(Some((_, id, _))) => { line.all.lock().unwrap().remove(&id); line.room.notify_all(); }
            }
        }
    }
}

// ---- просьбы

const ENV: [(&str, &str); 14] = [("PATH", "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/root/.local/bin"), ("HOME", "/root"), ("USER", "root"), ("LANG", "C.UTF-8"), ("TERM", "xterm-256color"), ("PIP_BREAK_SYSTEM_PACKAGES", "1"), ("PIP_DISABLE_PIP_VERSION_CHECK", "1"), ("PYTHONUNBUFFERED", "1"), ("MPLBACKEND", "Agg"),
    ("http_proxy", "http://127.0.0.1:3128"), ("https_proxy", "http://127.0.0.1:3128"), ("HTTP_PROXY", "http://127.0.0.1:3128"), ("HTTPS_PROXY", "http://127.0.0.1:3128"), ("no_proxy", "localhost,127.0.0.1")];

fn act(what: &str, a: &[&str], w: Way, rx: Receiver<Option<Vec<u8>>>) {
    let r = match what {
        "run" => run(a, &w, rx),
        "put" => put(a, &w, rx),
        "get" => (|| { let mut f = File::open(a[0])?; let mut b = vec![0; PIECE - 1]; loop { let n = f.read(&mut b)?; if n == 0 { return Ok(0); } if !w.tag(1, &b[..n]) { return Ok(1); } } })(),
        "wake" => { let ms: i64 = a[0].parse().unwrap_or(0); unsafe { clock_settime(0, &Timespec { sec: ms / 1000, nsec: ms % 1000 * 1_000_000 }); } if let (Some(s), Ok(mut f)) = (a.get(1), File::options().write(true).open("/dev/urandom")) { let _ = f.write_all(s.as_bytes()); } Ok(0) }
        "nap" => { unsafe { sync(); } let _ = fs::write("/proc/sys/vm/drop_caches", "3"); let _ = fs::write("/proc/sys/vm/compact_memory", "1"); unsafe { sync(); } Ok(0) }
        "off" => { w.end(0); std::thread::sleep(Duration::from_millis(60)); off() }
        _ => Err(std::io::Error::other("неизвестная просьба")),
    };
    match r { Ok(code) => w.end(code), Err(e) => { w.tag(4, e.to_string().as_bytes()); w.end(-1); } }
}

fn put(a: &[&str], w: &Way, rx: Receiver<Option<Vec<u8>>>) -> std::io::Result<i32> {
    let p = std::path::Path::new(a[0]);
    if let Some(d) = p.parent() { fs::create_dir_all(d)?; }
    // сначала рядом, потом на место: обрыв не испортит прежний файл
    let tmp = format!("{}.nibox", a[0]);
    let mut f = File::create(&tmp)?;
    while let Ok(Some(b)) = rx.recv() { f.write_all(&b)?; w.ate(b.len()); }
    drop(f);
    if a.get(1) == Some(&"x") { use std::os::unix::fs::PermissionsExt; fs::set_permissions(&tmp, fs::Permissions::from_mode(0o755))?; }
    fs::rename(&tmp, p)?;
    Ok(0)
}

/// run: сколько секунд ждать, папка, часовой пояс. Дальше потоком сам сценарий.
fn run(a: &[&str], w: &Way, rx: Receiver<Option<Vec<u8>>>) -> std::io::Result<i32> {
    let limit = Duration::from_secs(a[0].parse().unwrap_or(120)); let dir = a.get(1).filter(|d| !d.is_empty()).unwrap_or(&"/root");
    let mut text = Vec::new();
    while let Ok(Some(b)) = rx.recv() { w.ate(b.len()); text.extend(b); }
    let _ = fs::create_dir_all(dir);
    let name = format!("/tmp/.run-{}", w.id); fs::write(&name, &text)?;
    let mut cmd = Command::new("/bin/sh");
    cmd.arg(&name).env_clear().envs(ENV).env("TZ", a.get(2).unwrap_or(&"UTC0")).current_dir(dir).stdin(Stdio::null()).stdout(Stdio::piped()).stderr(Stdio::piped());
    unsafe { cmd.pre_exec(|| { setsid(); Ok(()) }); }
    let mut kid = cmd.spawn()?; let pid = kid.id() as c_int;
    let pump = |mut from: Box<dyn Read + Send>, t: u8| { let w = w.clone(); std::thread::spawn(move || { let mut b = vec![0; PIECE - 1]; loop { match from.read(&mut b) { Ok(0) | Err(_) => return, Ok(n) => if !w.tag(t, &b[..n]) { unsafe { kill(-pid, 9); } return; } } } }) };
    let (o, e) = (pump(Box::new(kid.stdout.take().unwrap()), 1), pump(Box::new(kid.stderr.take().unwrap()), 2));
    let from = Instant::now(); let mut late = false;
    let code = loop {
        if let Some(s) = kid.try_wait()? { use std::os::unix::process::ExitStatusExt; break s.code().unwrap_or_else(|| 128 + s.signal().unwrap_or(0)); }
        // поток закрыли — человек нажал «Стоп»
        let gone = !w.line.all.lock().unwrap().contains_key(&w.id);
        if (from.elapsed() > limit || gone) && !late { late = true; unsafe { kill(-pid, 15); std::thread::sleep(Duration::from_millis(300)); kill(-pid, 9); } }
        std::thread::sleep(Duration::from_millis(if from.elapsed() < Duration::from_millis(400) { 4 } else { 40 }));
    };
    // фоновая программа держит вывод открытым — её не ждём
    let wait = Instant::now(); while !(o.is_finished() && e.is_finished()) && wait.elapsed() < Duration::from_millis(400) { std::thread::sleep(Duration::from_millis(3)); }
    let _ = fs::remove_file(&name);
    if late { w.tag(4, format!("Остановлено: дольше {} с", limit.as_secs()).as_bytes()); return Ok(124); }
    Ok(code)
}

/// Единственный путь наружу.
fn proxy(line: Arc<Line>) {
    let l = loop { match TcpListener::bind("127.0.0.1:3128") { Ok(l) => break l, Err(_) => std::thread::sleep(Duration::from_millis(100)) } };
    for s in l.incoming().flatten() {
        let id = line.next.fetch_add(2, Relaxed); let (w, rx) = line.add(id);
        line.write(OPEN, id, b"net"); let _ = s.set_nodelay(true);
        std::thread::spawn(move || relay(s, w, rx));
    }
}
fn relay(s: TcpStream, w: Way, rx: Receiver<Option<Vec<u8>>>) {
    let (Ok(mut from), up) = (s.try_clone(), w.clone()) else { return w.close() };
    let t = std::thread::spawn(move || { let mut b = vec![0; PIECE]; loop { match from.read(&mut b) { Ok(0) | Err(_) => return up.eof(), Ok(n) => if !up.send(&b[..n]) { return; } } } });
    let mut to = s;
    while let Ok(Some(b)) = rx.recv() { if to.write_all(&b).is_err() { break; } w.ate(b.len()); }
    let _ = to.shutdown(std::net::Shutdown::Write);
    let _ = t.join(); let _ = to.shutdown(std::net::Shutdown::Both); w.close();
}
