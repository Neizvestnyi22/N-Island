//! Дверь для приложения: включить, говорить потоками, усыпить. Все размеры и номера проверяются на этой стороне.

use super::{Machine, Shared, disk::Disk, mux::*};
use std::collections::{HashMap, VecDeque};
use std::sync::atomic::Ordering::Relaxed;
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

pub struct Host {
    sh: Arc<Shared>, cpu: Mutex<Option<std::thread::JoinHandle<Option<Machine>>>>, kernel: u64,
    /// Сколько ещё можно отправить в каждый поток.
    room: Mutex<HashMap<u32, usize>>, freed: Condvar,
    inbox: Mutex<(Reader, VecDeque<(u8, u32, Vec<u8>)>)>,
}

fn mark(k: &[u8], r: &[u8]) -> u64 { k.chunks(4096).chain(r.chunks(4096)).fold(k.len() as u64, |a, c| (a ^ c[0] as u64 ^ (c[c.len() / 2] as u64) << 8 ^ (c[c.len() - 1] as u64) << 16).wrapping_mul(0x100_0000_01B3).rotate_left(17)) }

impl Host {
    pub fn start(mb: usize, kernel: &[u8], initrd: &[u8], disk: Arc<Disk>, nap: Option<&[u8]>, seed: u64, setup: bool) -> Option<Box<Host>> {
        let id = mark(kernel, initrd) ^ mb as u64;
        let args = if setup { "console=hvc0 quiet loglevel=4 panic=-1 nibox.setup" } else { "console=hvc0 quiet loglevel=3 panic=-1" };
        let mut m = Machine::new(mb, kernel, initrd, Some(disk), args, seed)?;
        if let Some(b) = nap { m.load(b, id)?; }
        let sh = m.shared.clone(); let back = sh.clone();
        let cpu = std::thread::Builder::new().name("nibox".into()).stack_size(if cfg!(debug_assertions) { 256 << 20 } else { 8 << 20 }).spawn(move || {
            let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(move || { m.run(); m })).ok();
            back.off.store(true, Relaxed); back.news.notify_all(); r
        }).ok()?;
        Some(Box::new(Host { sh, cpu: Mutex::new(Some(cpu)), kernel: id, room: Default::default(), freed: Condvar::new(), inbox: Default::default() }))
    }

    fn raw(&self, kind: u8, id: u32, b: &[u8]) { let mut q = self.sh.mail.lock().unwrap(); frame(&mut q.down, kind, id, b); self.sh.poke.store(true, Relaxed); self.sh.wake.notify_all(); }

    pub fn open(&self, id: u32, head: &[u8]) -> bool { if head.len() > PIECE { return false; } self.room.lock().unwrap().insert(id, WINDOW); self.raw(OPEN, id, head); true }

    /// Отправить в поток; пустой кусок — «всё сказал». false — поток закрыт или компьютер выключен.
    pub fn send(&self, id: u32, mut b: &[u8]) -> bool {
        if b.is_empty() { if !self.room.lock().unwrap().contains_key(&id) { return false; } self.raw(DATA, id, b); return true; }
        while !b.is_empty() {
            let mut g = self.room.lock().unwrap();
            let n = loop {
                if self.sh.off.load(Relaxed) { return false; }
                match g.get_mut(&id) { None => return false, Some(r) if *r > 0 => { let n = b.len().min(PIECE).min(*r); *r -= n; break n; } _ => g = self.freed.wait_timeout(g, Duration::from_millis(200)).unwrap().0 }
            };
            drop(g); self.raw(DATA, id, &b[..n]); b = &b[n..];
        }
        true
    }
    pub fn ate(&self, id: u32, n: u32) { self.raw(ROOM, id, &n.to_le_bytes()); }
    pub fn close(&self, id: u32) { if self.room.lock().unwrap().remove(&id).is_some() { self.raw(CLOSE, id, &[]); } self.freed.notify_all(); }

    /// Следующее событие. None — ничего не случилось за это время; вид 0 — компьютер выключился.
    pub fn next(&self, wait: Duration) -> Option<(u8, u32, Vec<u8>)> {
        let till = Instant::now() + wait;
        loop {
            {
                let mut g = self.inbox.lock().unwrap();
                while let Some(f) = g.1.pop_front() {
                    match f.0 {
                        ROOM => { if f.2.len() == 4 && let Some(r) = self.room.lock().unwrap().get_mut(&f.1) { *r = (*r + u32::from_le_bytes([f.2[0], f.2[1], f.2[2], f.2[3]]) as usize).min(WINDOW); } self.freed.notify_all(); }
                        OPEN if f.1 != 0 => { self.room.lock().unwrap().insert(f.1, WINDOW); return Some(f); }
                        CLOSE => { self.room.lock().unwrap().remove(&f.1); self.freed.notify_all(); return Some(f); }
                        _ => return Some(f),
                    }
                }
            }
            let off = self.sh.off.load(Relaxed);
            let up = { let q = self.sh.mail.lock().unwrap(); let mut q = if q.up.is_empty() && !off { self.sh.news.wait_timeout(q, till.saturating_duration_since(Instant::now()).min(Duration::from_millis(250))).unwrap().0 } else { q }; std::mem::take(&mut q.up) };
            // освободилось место — пусть компьютер продолжает
            if !up.is_empty() { self.sh.poke.store(true, Relaxed); self.sh.wake.notify_all(); }
            let mut g = self.inbox.lock().unwrap();
            g.0.push(&up);
            loop { match g.0.next() { Ok(Some(f)) => g.1.push_back(f), Ok(None) => break, Err(()) => { self.sh.stop.store(true, Relaxed); self.sh.wake.notify_all(); return Some((0, 1, vec![])); } } }
            if g.1.is_empty() { if off { return Some((0, 0, vec![])); } if Instant::now() >= till { return None; } }
        }
    }

    pub fn log(&self) -> Vec<u8> { std::mem::take(&mut self.sh.mail.lock().unwrap().log) }
    pub fn stat(&self) -> [u64; 4] { [self.sh.done.load(Relaxed), self.sh.busy_us.load(Relaxed), self.sh.disk_ops.load(Relaxed), self.sh.off.load(Relaxed) as u64] }

    /// Остановить. nap — вернуть память для сна.
    pub fn stop(&self, nap: bool) -> Option<Vec<u8>> {
        self.sh.stop.store(true, Relaxed); { let _g = self.sh.mail.lock().unwrap(); self.sh.wake.notify_all(); }
        self.freed.notify_all();
        let mut m = self.cpu.lock().unwrap().take()?.join().ok()??;
        // выключился сам — будить нечего
        if !nap || m.halted { return None; }
        Some(m.save(self.kernel))
    }
}

// ---- для C#

/// Диск: открыт всё время, пока работает приложение. from — заводские куски, path — изменения. Ноль — папка занята другим N-Island или недоступна.
/// # Safety
/// Обе строки — UTF-16 указанной длины.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_disk(from: *const u16, fl: usize, path: *const u16, pl: usize, mb: u32) -> *const Disk {
    if from.is_null() || path.is_null() { return std::ptr::null(); }
    let text = |p, n| String::from_utf16(unsafe { std::slice::from_raw_parts(p, n) }).ok();
    let (Some(b), Some(p)) = (text(from, fl), text(path, pl)) else { return std::ptr::null() };
    Disk::open(Some(b.as_ref()), p.as_ref(), (mb as u64) << 20).map_or(std::ptr::null(), |d| Arc::into_raw(Arc::new(d)))
}
/// # Safety
/// d — из box_disk и больше нигде не используется.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_disk_free(d: *const Disk) { if !d.is_null() { drop(unsafe { Arc::from_raw(d) }); } }

/// Включить. Ноль — не вышло: мало памяти или файл сна не подошёл.
/// # Safety
/// Указатели ведут на буферы указанной длины; disk — из box_disk и ещё не освобождён.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_start(mb: u32, kernel: *const u8, kl: usize, start: *const u8, sl: usize, disk: *const Disk, nap: *const u8, nl: usize, seed: u64, setup: i32) -> *const Host {
    let r = std::panic::catch_unwind(|| {
        let bytes = |p: *const u8, n: usize| if p.is_null() || n == 0 { &[][..] } else { unsafe { std::slice::from_raw_parts(p, n) } };
        if disk.is_null() || !(64..=2048).contains(&mb) { return None; }
        let disk = unsafe { Arc::increment_strong_count(disk); Arc::from_raw(disk) };
        Host::start(mb as usize, bytes(kernel, kl), bytes(start, sl), disk, (nl > 0).then(|| bytes(nap, nl)), seed, setup != 0)
    });
    r.ok().flatten().map_or(std::ptr::null(), |b| Box::into_raw(b) as *const Host)
}
macro_rules! host { ($h:ident, $no:expr, $e:expr) => { match unsafe { $h.as_ref() } { None => $no, Some($h) => std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| $e)).unwrap_or($no) } } }

/// Вид 1 — открыть поток, 2 — данные, 3 — закрыть, 4 — прочитано столько-то (len).
/// # Safety
/// h — из box_start и ещё не освобождён; b — буфер длины len (для вида 4 не читается).
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_send(h: *const Host, kind: u32, id: u32, b: *const u8, len: usize) -> i32 {
    host!(h, 0, {
        if kind == 4 { h.ate(id, len as u32); return 1; }
        let b = if len == 0 { &[][..] } else { unsafe { std::slice::from_raw_parts(b, len) } };
        match kind { 1 => h.open(id, b) as i32, 2 => h.send(id, b) as i32, 3 => { h.close(id); 1 } _ => 0 }
    })
}
/// Событие: вид в kind, номер потока в id, данные в b. Возвращает длину или −1, если за это время ничего.
/// # Safety
/// b вмещает не меньше 16 КБ.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_next(h: *const Host, ms: u32, kind: *mut u32, id: *mut u32, b: *mut u8, cap: usize) -> i32 {
    host!(h, -1, match h.next(Duration::from_millis(ms as u64)) {
        None => -1,
        Some((k, i, d)) => { let n = d.len().min(cap); unsafe { *kind = k as u32; *id = i; std::ptr::copy_nonoverlapping(d.as_ptr(), b, n); } n as i32 }
    })
}
/// # Safety
/// out — четыре числа.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_stat(h: *const Host, out: *mut u64) { host!(h, (), unsafe { std::ptr::copy_nonoverlapping(h.stat().as_ptr(), out, 4) }) }
/// # Safety
/// b — буфер длины cap.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_log(h: *const Host, b: *mut u8, cap: usize) -> i32 { host!(h, 0, { let l = h.log(); let l = &l[l.len().saturating_sub(cap)..]; unsafe { std::ptr::copy_nonoverlapping(l.as_ptr(), b, l.len()) }; l.len() as i32 }) }
/// Остановить; со сном — память пишется в файл path. 1 — записано.
/// # Safety
/// path — UTF-16 длины pl или пусто. После вызова h ещё жив: его освобождает box_free.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_stop(h: *const Host, path: *const u16, pl: usize) -> i32 {
    host!(h, 0, {
        let Some(b) = h.stop(pl > 0) else { return 0 };
        let Ok(p) = String::from_utf16(unsafe { std::slice::from_raw_parts(path, pl) }) else { return 0 };
        let tmp = p.clone() + ".new";
        (std::fs::write(&tmp, b).is_ok() && std::fs::rename(&tmp, &p).is_ok()) as i32
    })
}
/// # Safety
/// h больше нигде не используется.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn box_free(h: *const Host) { if !h.is_null() { let h = unsafe { Box::from_raw(h as *mut Host) }; h.stop(false); } }
