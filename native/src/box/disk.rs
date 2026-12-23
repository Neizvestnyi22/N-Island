//! Диск компьютера — папка с кусками по 4 МБ. Пустых кусков нет вовсе, поэтому места занято ровно столько, сколько нужно,
//! а защитник Windows после изменений перепроверяет один кусок, а не весь диск.
//! Заводские куски лежат отдельно и никогда не меняются: первая запись делает копию. «Вернуть как было» — просто убрать копии.

use std::fs::File;
use std::os::windows::fs::{FileExt, OpenOptionsExt};
use std::path::{Path, PathBuf};
use std::sync::Mutex;

pub const PIECE: u64 = 4 << 20;

pub struct Disk { base: Option<PathBuf>, dir: PathBuf, size: u64, _lock: File, open: Mutex<Vec<Slot>> }
#[derive(Default)]
enum Slot { #[default] Unknown, Empty, Base(File), On(File) }

impl Disk {
    /// Открыть. Пока диск открыт, второй раз его не откроет никто: две копии компьютера испортили бы файлы.
    pub fn open(base: Option<&Path>, dir: &Path, size: u64) -> Option<Disk> {
        std::fs::create_dir_all(dir).ok()?;
        let lock = File::options().write(true).create(true).truncate(false).share_mode(0).open(dir.join("lock")).ok()?;
        Some(Disk { base: base.map(PathBuf::from), dir: dir.into(), size, _lock: lock, open: Mutex::new((0..size.div_ceil(PIECE)).map(|_| Slot::Unknown).collect()) })
    }
    pub fn size(&self) -> u64 { self.size }
    fn find(&self, n: usize) -> std::io::Result<Slot> {
        let gone = |e: &std::io::Error| e.kind() == std::io::ErrorKind::NotFound; let name = format!("{n:04}");
        match File::options().read(true).write(true).open(self.dir.join(&name)) { Ok(f) => return Ok(Slot::On(f)), Err(e) if gone(&e) => {} Err(e) => return Err(e) }
        match self.base.as_ref().map(|b| File::open(b.join(&name))) { Some(Ok(f)) => Ok(Slot::Base(f)), Some(Err(e)) if !gone(&e) => Err(e), _ => Ok(Slot::Empty) }
    }
    /// Кусок, в который можно писать: заводской сначала копируется. Копия встаёт на место целиком — обрыв не оставит половину.
    fn make(&self, n: usize) -> std::io::Result<Slot> {
        let name = format!("{n:04}"); let to = self.dir.join(&name);
        if let Some(from) = self.base.as_ref().map(|b| b.join(&name)).filter(|p| p.exists()) { let tmp = self.dir.join("new"); std::fs::copy(from, &tmp)?; std::fs::rename(&tmp, &to)?; }
        Ok(Slot::On(File::options().read(true).write(true).create(true).truncate(false).open(to)?))
    }

    fn each(&self, at: u64, len: usize, make: bool, wipe: bool, mut f: impl FnMut(Option<&File>, std::ops::Range<usize>, u64) -> bool) -> bool {
        if at.checked_add(len as u64).is_none_or(|e| e > self.size) { return false; }
        let mut all = self.open.lock().unwrap(); let mut done = 0;
        while done < len {
            let p = at + done as u64; let (n, off) = ((p / PIECE) as usize, p % PIECE); let k = (len - done).min((PIECE - off) as usize);
            if matches!(all[n], Slot::Unknown) { match self.find(n) { Ok(x) => all[n] = x, Err(_) => return false } }
            if make && !matches!(all[n], Slot::On(_)) || wipe && matches!(all[n], Slot::Base(_)) { match self.make(n) { Ok(x) => all[n] = x, Err(_) => return false } }
            if !f(match &all[n] { Slot::On(f) | Slot::Base(f) => Some(f), _ => None }, done..done + k, off) { return false; }
            done += k;
        }
        true
    }

    pub fn read(&self, b: &mut [u8], at: u64) -> bool {
        let len = b.len();
        self.each(at, len, false, false, |f, r, off| {
            let b = &mut b[r]; let mut n = 0;
            // дальше конца куска — нули
            if let Some(f) = f { while n < b.len() { match f.seek_read(&mut b[n..], off + n as u64) { Ok(0) => break, Ok(k) => n += k, Err(_) => return false } } }
            b[n..].fill(0); true
        })
    }
    pub fn write(&self, b: &[u8], at: u64) -> bool {
        // нулями пустое место не заполняем
        let zero = b.iter().all(|&x| x == 0);
        self.each(at, b.len(), !zero, true, |f, r, off| { let Some(f) = f else { return true }; let b = &b[r]; let mut n = 0; while n < b.len() { match f.seek_write(&b[n..], off + n as u64) { Ok(0) | Err(_) => return false, Ok(k) => n += k } } true })
    }
    pub fn sync(&self) -> bool { self.open.lock().unwrap().iter().all(|s| match s { Slot::On(f) => f.sync_data().is_ok(), _ => true }) }
}

#[cfg(test)]
mod tests {
    use super::{Disk, PIECE};
    #[test]
    fn box_disk() {
        let dir = std::env::temp_dir().join(format!("nibox-{}", std::process::id()));
        let base = dir.with_extension("base");
        {
            let d = Disk::open(Some(&base), &dir, 5 * PIECE).unwrap();
            assert!(Disk::open(Some(&base), &dir, 5 * PIECE).is_none(), "диск открылся дважды");
            let mut b = vec![1u8; 9000]; assert!(d.read(&mut b, PIECE - 4000) && b.iter().all(|&x| x == 0));
            std::fs::create_dir_all(&base).unwrap(); std::fs::write(base.join("0002"), vec![9u8; PIECE as usize]).unwrap();
            assert!(d.read(&mut b, 2 * PIECE) && b[0] == 9 && d.write(&[0; 10], 2 * PIECE) && d.read(&mut b, 2 * PIECE) && b[9] == 0 && b[10] == 9);
            assert!(std::fs::read(base.join("0002")).unwrap().iter().all(|&x| x == 9), "заводской кусок изменился");
            assert!(d.write(&[0; 5000], 3 * PIECE) && !dir.join("0003").exists(), "пустой кусок занял место");
            let v: Vec<u8> = (0..9000).map(|i| i as u8 | 1).collect(); assert!(d.write(&v, PIECE - 4000)); assert!(d.read(&mut b, PIECE - 4000) && b == v);
            assert!(!d.write(&v, 5 * PIECE - 10) && !d.read(&mut b, u64::MAX - 5), "вышли за край диска");
        }
        let d = Disk::open(Some(&base), &dir, 5 * PIECE).unwrap(); let mut b = [0u8; 1]; assert!(d.read(&mut b, PIECE - 4000) && b[0] == 1);
        drop(d); for x in [dir, base] { let _ = std::fs::remove_dir_all(x); }
    }
}
