//! Бригада: несколько потоков, которые ждут работу между кадрами. Запускать новые на каждый кадр в Windows дороже самой работы.

use std::panic::{AssertUnwindSafe, catch_unwind, resume_unwind};
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering::*};
use std::sync::{Arc, Condvar, Mutex, OnceLock};

type Work = dyn Fn(usize) + Sync;

struct Job {
    work: *const Work,
    parts: usize,
    next: AtomicUsize,
    left: AtomicUsize,
    broken: AtomicBool,
}
// SAFETY: `work` живёт, пока `each` не дождётся всех частей; сама работа — `Sync`
unsafe impl Send for Job {}
unsafe impl Sync for Job {}

#[derive(Default)]
struct Crew {
    busy: Mutex<()>,
    board: Mutex<(u64, Option<Arc<Job>>)>,
    go: Condvar,
    done: Condvar,
}

/// Сколько рук, считая того, кто позвал: половина ядер, но не больше четырёх.
pub fn hands() -> usize {
    static N: OnceLock<usize> = OnceLock::new();
    *N.get_or_init(|| std::thread::available_parallelism().map_or(1, |n| (n.get() / 2).clamp(1, 4)))
}

fn crew() -> &'static Crew {
    static ONE: OnceLock<Crew> = OnceLock::new();
    static HIRED: OnceLock<()> = OnceLock::new();
    let c = ONE.get_or_init(Crew::default);
    HIRED.get_or_init(|| for _ in 1..hands() { let _ = std::thread::Builder::new().name("nisland-show".into()).stack_size(256 << 10).spawn(move || serve(c)); });
    c
}

fn serve(c: &'static Crew) {
    let mut seen = 0;
    loop {
        let job = {
            let mut b = c.board.lock().unwrap_or_else(|e| e.into_inner());
            loop {
                if b.0 != seen { seen = b.0; if let Some(j) = &b.1 { break j.clone(); } }
                b = c.go.wait(b).unwrap_or_else(|e| e.into_inner());
            }
        };
        take(c, &job);
    }
}

/// Разбирать части, пока есть.
fn take(c: &Crew, job: &Job) {
    loop {
        let i = job.next.fetch_add(1, Relaxed);
        if i >= job.parts { return; }
        // SAFETY: часть взята, значит `each` ещё ждёт и работа жива
        if catch_unwind(AssertUnwindSafe(|| unsafe { (*job.work)(i) })).is_err() { job.broken.store(true, Relaxed); }
        if job.left.fetch_sub(1, AcqRel) == 1 {
            let _b = c.board.lock();
            c.done.notify_all();
        }
    }
}

/// Сделать части 0..parts вместе. Если бригада занята другим окном — в одиночку.
pub fn each(parts: usize, work: impl Fn(usize) + Sync) {
    let alone = || for i in 0..parts { work(i) };
    if parts < 2 || hands() < 2 { return alone(); }
    let c = crew();
    let Ok(_mine) = c.busy.try_lock() else { return alone() };
    let work: &(dyn Fn(usize) + Sync + '_) = &work;
    // SAFETY: только продлеваем время жизни ссылки: ниже ждём, пока все части закончатся
    let work: *const Work = unsafe { std::mem::transmute::<&(dyn Fn(usize) + Sync + '_), &'static Work>(work) };
    let job = Arc::new(Job { work, parts, next: AtomicUsize::new(0), left: AtomicUsize::new(parts), broken: AtomicBool::new(false) });
    {
        let mut b = c.board.lock().unwrap_or_else(|e| e.into_inner());
        b.0 += 1;
        b.1 = Some(job.clone());
    }
    c.go.notify_all();
    take(c, &job);
    let mut b = c.board.lock().unwrap_or_else(|e| e.into_inner());
    while job.left.load(Acquire) > 0 { b = c.done.wait(b).unwrap_or_else(|e| e.into_inner()); }
    b.1 = None;
    drop(b);
    if job.broken.load(Relaxed) { resume_unwind(Box::new("часть кадра не получилась")); }
}

/// Строки `w` из `out` — по частям. `line(номер, строка)`.
pub fn rows<T: Send>(out: &mut [T], w: usize, line: impl Fn(usize, &mut [T]) + Sync) {
    let h = out.len() / w.max(1);
    let small = out.len() < 24_000;
    let parts = if small { 1 } else { (hands() * 2).min(h) };
    let parts = parts.max(1);
    let all = Shared::new(out);
    each(parts, move |p| {
        for y in h * p / parts..h * (p + 1) / parts {
            // SAFETY: строка `y` достаётся только одной части
            line(y, unsafe { all.part(y * w, w) });
        }
    });
}

/// Картинка, которую пишут по непересекающимся кускам.
pub struct Shared<'a, T>(*mut T, usize, std::marker::PhantomData<&'a mut [T]>);
// SAFETY: одинаковые куски разным потокам не выдаются — за этим следит тот, кто зовёт `part`
unsafe impl<T: Send> Send for Shared<'_, T> {}
unsafe impl<T: Send> Sync for Shared<'_, T> {}

impl<'a, T> Shared<'a, T> {
    pub fn new(all: &'a mut [T]) -> Self { Shared(all.as_mut_ptr(), all.len(), std::marker::PhantomData) }
    /// Кусок с места `from` длиной `n`.
    ///
    /// # Safety
    /// Один и тот же кусок нельзя брать дважды одновременно.
    #[allow(clippy::mut_from_ref)]
    pub unsafe fn part(&self, from: usize, n: usize) -> &mut [T] {
        assert!(from + n <= self.1);
        // SAFETY: границы проверены, пересечения исключает вызывающий
        unsafe { std::slice::from_raw_parts_mut(self.0.add(from), n) }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_row_once_even_from_two_windows() {
        std::thread::scope(|t| for _ in 0..3 { t.spawn(|| for round in 0..200usize {
            let mut a = vec![0usize; 300 * 200];
            rows(&mut a, 300, |y, r| for v in r { *v += y + round; });
            assert!(a.iter().enumerate().all(|(i, v)| *v == i / 300 + round));
        }); });
    }

    #[test]
    fn a_broken_part_is_reported_and_the_crew_survives() {
        assert!(catch_unwind(|| each(8, |i| assert!(i != 5))).is_err());
        let n = AtomicUsize::new(0);
        each(8, |_| { n.fetch_add(1, Relaxed); });
        assert_eq!(n.load(Relaxed), 8);
    }
}
