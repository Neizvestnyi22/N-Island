//! Карта диска. Папка обходится один раз в несколько потоков, и из этого одного обхода берётся всё: сколько занимает каждая
//! папка, самые большие файлы, одинаковые файлы, пустые папки, разбивка по типам. Файлы только читаются.

use std::collections::HashMap;
use std::ffi::{OsStr, OsString};
use std::io::{Read, Seek, SeekFrom};
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::os::windows::fs::{MetadataExt, OpenOptionsExt};
use std::os::windows::io::AsRawHandle;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicI64, AtomicUsize, Ordering::Relaxed};
use std::sync::{Condvar, Mutex};

/// Ссылки на другие папки не обходим, файлы из облака не трогаем: чтение заставило бы их скачаться.
const SKIP_DIR: u32 = 0x400;
const CLOUD: u32 = 0x1000 | 0x4_0000 | 0x40_0000;

/// Ход работы: C# показывает его и может остановить обход.
#[repr(C)]
pub struct Progress {
    pub files: AtomicI64,
    pub bytes: AtomicI64,
    pub stop: AtomicI64,
}

struct Dir {
    name: OsString,
    parent: u32,
    /// Байтов и файлов прямо в этой папке; после обхода — вместе со всем, что внутри.
    bytes: u64,
    files: u64,
    /// Есть что-то кроме пустых папок: файл, ссылка или закрытая для нас папка.
    solid: bool,
}

pub struct File {
    dir: u32,
    name: OsString,
    size: u64,
    time: i64,
}

pub struct Tree {
    dirs: Vec<Dir>,
    files: Vec<File>,
    kinds: Vec<(String, u64, u64)>,
}

#[derive(Default)]
struct Shared {
    dirs: Vec<Dir>,
    todo: Vec<(u32, PathBuf)>,
    busy: usize,
}

fn cores() -> usize {
    std::thread::available_parallelism().map_or(2, |n| n.get()).clamp(2, 8)
}

impl Tree {
    /// `min` — файлы от этого размера запоминаются поимённо; остальные только считаются. `skip` — какие атрибуты пропускать.
    pub fn walk(roots: &[PathBuf], min: u64, skip: u32, p: &Progress) -> Tree {
        let first = Dir { name: OsString::new(), parent: 0, bytes: 0, files: 0, solid: false };
        let mut start = Shared { dirs: vec![first], ..Default::default() };
        for r in roots {
            start.todo.push((start.dirs.len() as u32, r.clone()));
            start.dirs.push(Dir { name: r.clone().into_os_string(), parent: 0, bytes: 0, files: 0, solid: true });
        }
        let (shared, wake, dead) = (Mutex::new(start), Condvar::new(), AtomicBool::new(false));
        let work = || {
            let mut mine: Vec<File> = Vec::new();
            let mut kinds: HashMap<OsString, (u64, u64)> = HashMap::new();
            loop {
                let (id, path) = {
                    let mut q = shared.lock().unwrap_or_else(|e| e.into_inner());
                    loop {
                        if p.stop.load(Relaxed) != 0 || dead.load(Relaxed) {
                            wake.notify_all();
                            return (mine, kinds);
                        }
                        if let Some(d) = q.todo.pop() {
                            q.busy += 1;
                            break d;
                        }
                        if q.busy == 0 {
                            return (mine, kinds);
                        }
                        q = wake.wait(q).unwrap_or_else(|e| e.into_inner());
                    }
                };
                let (mut bytes, mut count, mut solid, mut subs) = (0u64, 0u64, false, Vec::new());
                match std::fs::read_dir(&path) {
                    Err(_) => solid = true, // закрытая папка — не пустая
                    Ok(list) => {
                        for e in list.flatten() {
                            let Ok(m) = e.metadata() else { solid = true; continue };
                            let a = m.file_attributes();
                            if m.is_dir() {
                                if a & (SKIP_DIR | skip) != 0 { solid = true } else { subs.push(e.file_name()) }
                                continue;
                            }
                            solid = true;
                            if a & skip != 0 {
                                continue;
                            }
                            // облачный файл места на диске почти не занимает
                            let size = if a & CLOUD != 0 { 0 } else { m.len() };
                            bytes += size;
                            count += 1;
                            let name = e.file_name();
                            let ext = std::path::Path::new(&name).extension().map(OsStr::to_ascii_lowercase).unwrap_or_default();
                            let k = kinds.entry(ext).or_default();
                            k.0 += size;
                            k.1 += 1;
                            if size >= min && size > 0 {
                                mine.push(File { dir: id, name, size, time: m.last_write_time() as i64 });
                            }
                        }
                    }
                }
                p.files.fetch_add(count as i64, Relaxed);
                p.bytes.fetch_add(bytes as i64, Relaxed);
                let mut q = shared.lock().unwrap_or_else(|e| e.into_inner());
                for name in subs {
                    if q.dirs.len() >= 4_000_000 { break }
                    let n = q.dirs.len() as u32;
                    q.todo.push((n, path.join(&name)));
                    q.dirs.push(Dir { name, parent: id, bytes: 0, files: 0, solid: true });
                }
                let d = &mut q.dirs[id as usize];
                (d.bytes, d.files) = (bytes, count);
                // пока папку не прочитали, она не пустая: обход могли прервать, а пустые предлагают удалить
                d.solid = solid || d.parent == 0;
                q.busy -= 1;
                drop(q);
                wake.notify_all();
            }
        };
        let (mut files, mut kinds) = (Vec::new(), HashMap::<OsString, (u64, u64)>::new());
        std::thread::scope(|s| {
            let all: Vec<_> = (0..cores()).map(|_| s.spawn(work)).collect();
            for t in all {
                let Ok((f, k)) = t.join() else { dead.store(true, Relaxed); wake.notify_all(); continue };
                files.extend(f);
                for (e, (b, c)) in k {
                    let x = kinds.entry(e).or_default();
                    x.0 += b;
                    x.1 += c;
                }
            }
        });
        let mut dirs = shared.into_inner().unwrap_or_else(|e| e.into_inner()).dirs;
        // дети всегда записаны после родителя, поэтому одного прохода с конца хватает
        for i in (1..dirs.len()).rev() {
            let (b, f, s, up) = (dirs[i].bytes, dirs[i].files, dirs[i].solid, dirs[i].parent as usize);
            dirs[up].bytes += b;
            dirs[up].files += f;
            dirs[up].solid |= s;
        }
        files.sort_unstable_by(|a, b| b.size.cmp(&a.size));
        let mut kinds: Vec<_> = kinds.into_iter().map(|(e, (b, c))| (e.to_string_lossy().into_owned(), b, c)).collect();
        kinds.sort_unstable_by_key(|k| std::cmp::Reverse(k.1));
        Tree { dirs, files, kinds }
    }

    fn path(&self, id: u32) -> PathBuf {
        let mut parts = Vec::new();
        let mut at = id;
        while at != 0 {
            parts.push(&self.dirs[at as usize].name);
            at = self.dirs[at as usize].parent;
        }
        parts.iter().rev().collect()
    }

    /// Папки внутри папки `id`, самые большие первыми: «номер, байты, файлы, имя».
    pub fn children(&self, id: u32, top: usize) -> Vec<u16> {
        let mut list: Vec<u32> = (1..self.dirs.len() as u32).filter(|&i| self.dirs[i as usize].parent == id).collect();
        list.sort_unstable_by_key(|&i| std::cmp::Reverse(self.dirs[i as usize].bytes));
        let mut out = Vec::new();
        for i in list.into_iter().take(top) {
            let d = &self.dirs[i as usize];
            line(&mut out, &[i as i64, d.bytes as i64, d.files as i64], &d.name);
        }
        out
    }

    /// Самые большие файлы: «байты, время, путь». `id` — только внутри этой папки (0 — везде), `deep` — и во вложенных.
    pub fn big(&self, id: u32, deep: bool, top: usize) -> Vec<u16> {
        let inside = |mut d: u32| {
            if id == 0 || d == id { return true }
            while deep && d != 0 {
                d = self.dirs[d as usize].parent;
                if d == id { return true }
            }
            false
        };
        let mut out = Vec::new();
        for f in self.files.iter().filter(|f| inside(f.dir)).take(top) {
            line(&mut out, &[f.size as i64, f.time], self.path(f.dir).join(&f.name).as_os_str());
        }
        out
    }

    pub fn kinds(&self, top: usize) -> Vec<u16> {
        let mut out = Vec::new();
        for (e, b, c) in self.kinds.iter().take(top) {
            line(&mut out, &[*b as i64, *c as i64], OsStr::new(e));
        }
        out
    }

    /// Папки, в которых нет ничего, кроме таких же пустых. Вложенные раньше внешних — в таком порядке их и удалять.
    pub fn empty(&self, top: usize) -> Vec<u16> {
        let mut out = Vec::new();
        for i in (1..self.dirs.len()).rev().filter(|&i| !self.dirs[i].solid).take(top) {
            line(&mut out, &[], self.path(i as u32).as_os_str());
        }
        out
    }

    /// Одинаковые файлы: «номер группы, байты, время, путь». Размер → начало, середина и конец → содержимое целиком.
    pub fn twins(&self, groups: usize, p: &Progress) -> Vec<u16> {
        let mut by_size: Vec<&[File]> = self.files.chunk_by(|a, b| a.size == b.size).filter(|g| g.len() > 1).collect();
        by_size.sort_by_key(|g| std::cmp::Reverse(g[0].size * (g.len() as u64 - 1)));
        let (next, done) = (AtomicUsize::new(0), Mutex::new(Vec::<(u64, Vec<&File>)>::new()));
        let work = || {
            while p.stop.load(Relaxed) == 0 {
                let Some(g) = by_size.get(next.fetch_add(1, Relaxed)) else { return };
                let mut quick: HashMap<[u8; 32], Vec<&File>> = HashMap::new();
                let mut seen = Vec::new();
                for f in *g {
                    let Some((id, h)) = print(&self.path(f.dir).join(&f.name), f.size, false, p) else { continue };
                    // два имени одного и того же файла места дважды не занимают
                    if !seen.contains(&id) {
                        seen.push(id);
                        quick.entry(h).or_default().push(f);
                    }
                }
                for q in quick.into_values().filter(|q| q.len() > 1) {
                    let mut full: HashMap<[u8; 32], Vec<&File>> = HashMap::new();
                    for f in q {
                        if let Some((_, h)) = print(&self.path(f.dir).join(&f.name), f.size, true, p) { full.entry(h).or_default().push(f) }
                    }
                    for mut same in full.into_values().filter(|s| s.len() > 1) {
                        same.sort_by_key(|f| f.time);
                        done.lock().unwrap_or_else(|e| e.into_inner()).push((same[0].size * (same.len() as u64 - 1), same));
                    }
                }
            }
        };
        std::thread::scope(|s| (0..cores() / 2).for_each(|_| { s.spawn(work); }));
        let mut done = done.into_inner().unwrap_or_else(|e| e.into_inner());
        done.sort_by_key(|(waste, _)| std::cmp::Reverse(*waste));
        let mut out = Vec::new();
        for (i, (_, g)) in done.iter().take(groups).enumerate() {
            for f in g {
                line(&mut out, &[i as i64, f.size as i64, f.time], self.path(f.dir).join(&f.name).as_os_str());
            }
        }
        out
    }
}

fn line(out: &mut Vec<u16>, nums: &[i64], text: &OsStr) {
    for n in nums {
        out.extend(n.to_string().encode_utf16());
        out.push(9);
    }
    out.extend(text.encode_wide());
    out.push(10);
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetFileInformationByHandle(file: *mut core::ffi::c_void, info: *mut [u32; 13]) -> i32;
}

/// Отпечаток файла и его настоящий номер на диске. Быстрый — по трём кускам, полный — по всему содержимому.
fn print(path: &std::path::Path, size: u64, full: bool, p: &Progress) -> Option<((u32, u32, u32), [u8; 32])> {
    const PART: usize = 64 << 10;
    let mut f = std::fs::OpenOptions::new().read(true).share_mode(7).open(path).ok()?;
    let mut info = [0u32; 13];
    // SAFETY: файл открыт, а структура Windows — ровно 13 чисел по 4 байта
    if unsafe { GetFileInformationByHandle(f.as_raw_handle(), &mut info) } == 0 {
        return None;
    }
    let mut h = crate::sum::sha256()?;
    let mut buf = vec![0u8; if full { 1 << 20 } else { PART }];
    if full {
        loop {
            let n = f.read(&mut buf).ok()?;
            if n == 0 { break }
            if p.stop.load(Relaxed) != 0 || !h.add(&buf[..n]) { return None }
            p.bytes.fetch_add(n as i64, Relaxed);
        }
    } else {
        for at in [0, size / 2, size.saturating_sub(PART as u64)] {
            f.seek(SeekFrom::Start(at)).ok()?;
            let n = f.read(&mut buf).ok()?;
            if !h.add(&buf[..n]) { return None }
        }
    }
    Some(((info[7], info[11], info[12]), h.done()?))
}

pub fn roots(list: &[u16]) -> Vec<PathBuf> {
    list.split(|&c| c == 0).filter(|r| !r.is_empty()).map(|r| PathBuf::from(OsString::from_wide(r))).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn idle() -> Progress { Progress { files: 0.into(), bytes: 0.into(), stop: 0.into() } }
    fn lines(v: Vec<u16>) -> Vec<String> { String::from_utf16(&v).unwrap().lines().map(str::to_string).collect() }

    #[test]
    fn stopped_walk_calls_nothing_empty() {
        let p = Progress { files: AtomicI64::new(0), bytes: AtomicI64::new(0), stop: AtomicI64::new(1) };
        let t = Tree::walk(&[std::env::temp_dir()], 1, 0, &p);
        assert!(t.empty(1000).is_empty());
    }

    #[test]
    fn map_twins_and_empty() {
        let dir = std::env::temp_dir().join(format!("ni-tree-{}", std::process::id()));
        let make = |p: &str, n: usize, seed: u8| {
            let f = dir.join(p);
            std::fs::create_dir_all(f.parent().unwrap()).unwrap();
            std::fs::write(f, (0..n).map(|i| (i as u8).wrapping_mul(7) ^ seed).collect::<Vec<_>>()).unwrap();
        };
        make("a/one.bin", 300_000, 1);
        make("a/deep/two.bin", 300_000, 1);
        make("b/other.bin", 300_000, 2); // тот же размер, другое содержимое
        make("b/small.txt", 10, 3);
        std::fs::create_dir_all(dir.join("пусто/ещё")).unwrap();
        std::fs::hard_link(dir.join("a/one.bin"), dir.join("a/link.bin")).unwrap();

        let p = idle();
        let t = Tree::walk(&[dir.clone()], 1000, 0, &p);
        assert_eq!((p.files.load(Relaxed), p.bytes.load(Relaxed)), (5, 1_200_010));
        let top = lines(t.children(1, 10));
        assert_eq!(top.len(), 3);
        assert!(top[0].ends_with("\t900000\t3\ta"), "{top:?}");
        assert!(top[1].ends_with("\t300010\t2\tb"));
        assert_eq!(lines(t.big(0, true, 10)).len(), 4);
        let a: u32 = top[0].split('\t').next().unwrap().parse().unwrap();
        assert_eq!((lines(t.big(a, false, 10)).len(), lines(t.big(a, true, 10)).len()), (2, 3));
        assert_eq!(lines(t.kinds(10))[0], "1200000\t4\tbin");
        let e = lines(t.empty(10));
        assert!(e.len() == 2 && e[0].ends_with("ещё") && e[1].ends_with("пусто"), "{e:?}");
        let w = lines(t.twins(10, &p));
        assert_eq!(w.len(), 2, "{w:?}"); // ссылка на тот же файл — не дубликат
        assert!(w.iter().all(|x| x.starts_with("0\t300000\t")));
        p.stop.store(1, Relaxed);
        assert!(t.twins(10, &p).is_empty());
        std::fs::remove_dir_all(&dir).unwrap();
    }

    #[test]
    #[ignore = "замер"]
    fn speed() {
        let p = idle();
        let t = std::time::Instant::now();
        let tree = Tree::walk(&[PathBuf::from(r"C:\Program Files")], 1 << 20, 0, &p);
        println!("{} файлов, {} папок, {:.1} ГБ за {:.2} с", p.files.load(Relaxed), tree.dirs.len(), p.bytes.load(Relaxed) as f64 / 1e9, t.elapsed().as_secs_f64());
    }
}
