//! Сколько места занимает папка: обход в несколько потоков, размер берётся прямо из списка папки, без открытия файлов.

use std::ffi::OsString;
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::os::windows::fs::MetadataExt;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering::Relaxed};
use std::sync::{Condvar, Mutex};
use std::time::{Duration, Instant};

#[repr(C)]
#[derive(Default, Debug, PartialEq)]
pub struct Total {
    pub bytes: i64,
    pub files: i64,
    /// 1 — время вышло, посчитано не всё.
    pub partial: i32,
    pub pad: i32,
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetCompressedFileSizeW(name: *const u16, high: *mut u32) -> u32;
}

/// Место на диске: у разрежённых файлов (кэши, диски виртуальных машин) оно меньше длины.
fn on_disk(path: &Path, length: u64) -> u64 {
    let name: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    let mut high = 0;
    // SAFETY: строка с нулём на конце и указатель на живую переменную
    let low = unsafe { GetCompressedFileSizeW(name.as_ptr(), &mut high) };
    let size = (high as u64) << 32 | low as u64;
    // 0xFFFFFFFF — признак ошибки; место больше длины тоже не бывает заметно
    if low == u32::MAX { length } else { size }
}

struct Queue {
    dirs: Vec<PathBuf>,
    /// Сколько потоков сейчас читают папку и могут добавить новые.
    busy: usize,
}

pub fn size(path: &[u16], skip: u32, real: bool, max_ms: u64) -> Total {
    let until = Instant::now() + Duration::from_millis(max_ms);
    let queue = Mutex::new(Queue { dirs: vec![PathBuf::from(OsString::from_wide(path))], busy: 0 });
    let (wake, stop) = (Condvar::new(), AtomicBool::new(false));
    let (bytes, files) = (AtomicU64::new(0), AtomicU64::new(0));

    let worker = || {
        loop {
            let dir = {
                let mut q = queue.lock().unwrap();
                loop {
                    if stop.load(Relaxed) {
                        return;
                    }
                    if let Some(d) = q.dirs.pop() {
                        q.busy += 1;
                        break d;
                    }
                    if q.busy == 0 {
                        return;
                    }
                    q = wake.wait(q).unwrap();
                }
            };
            let (mut sum, mut count, mut found) = (0u64, 0u64, Vec::new());
            // нет доступа к папке — просто пропускаем её
            for e in std::fs::read_dir(&dir).into_iter().flatten().flatten() {
                let Ok(m) = e.metadata() else { continue };
                if m.file_attributes() & skip != 0 {
                    continue;
                }
                if m.is_dir() {
                    found.push(e.path());
                    continue;
                }
                let len = m.len();
                sum += if real && len > 512 << 20 { on_disk(&e.path(), len) } else { len };
                count += 1;
                if count & 255 == 0 && Instant::now() > until {
                    stop.store(true, Relaxed);
                    break;
                }
            }
            bytes.fetch_add(sum, Relaxed);
            files.fetch_add(count, Relaxed);
            let mut q = queue.lock().unwrap();
            q.busy -= 1;
            q.dirs.append(&mut found);
            if Instant::now() > until && (!q.dirs.is_empty() || q.busy > 0) {
                stop.store(true, Relaxed);
            }
            drop(q);
            wake.notify_all();
        }
    };

    let threads = std::thread::available_parallelism().map_or(2, |n| n.get()).clamp(1, 4);
    std::thread::scope(|s| {
        for _ in 1..threads {
            // поток не создался (мало памяти) — остальные справятся без него
            let _ = std::thread::Builder::new().stack_size(512 << 10).spawn_scoped(s, worker);
        }
        worker();
    });
    Total { bytes: bytes.into_inner() as i64, files: files.into_inner() as i64, partial: stop.into_inner() as i32, pad: 0 }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wide(p: &Path) -> Vec<u16> {
        p.as_os_str().encode_wide().collect()
    }

    #[test]
    fn counts_the_source_folder() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("src");
        fn sum(p: &Path) -> u64 { std::fs::read_dir(p).unwrap().map(|e| e.unwrap()).map(|e| { let m = e.metadata().unwrap(); if m.is_dir() { sum(&e.path()) } else { m.len() } }).sum() }
        let t = size(&wide(&root), 0, true, 5000);
        assert_eq!((t.bytes as u64, t.partial), (sum(&root), 0));
        assert!(t.files >= 8);
    }

    #[test]
    fn missing_folder_is_empty() {
        assert_eq!(size(&wide(Path::new("C:\\нет такой папки 12345")), 0, false, 1000), Total::default());
    }
}
