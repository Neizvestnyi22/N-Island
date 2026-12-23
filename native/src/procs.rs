//! Процессы и соединения одним запросом к Windows. .NET открывает каждый процесс отдельно и не видит нагрузку чужих;
//! здесь за один вызов приходит всё сразу, как в «Диспетчере задач».

use core::ffi::c_void;

#[repr(C)]
struct Info {
    next: u32,
    threads: u32,
    /// Память, которую не с кем разделить, — её и показывает «Диспетчер задач».
    private: i64,
    _faults: [u32; 2],
    _cycles: u64,
    created: i64,
    user: i64,
    kernel: i64,
    name_len: u16,
    _name_max: u16,
    name: *const u16,
    _priority: i32,
    pid: *const c_void,
    parent: *const c_void,
    _handles: u32,
    session: u32,
    _key: usize,
    _virtual: [usize; 2],
    _page_faults: u32,
    _sets: [usize; 9],
    _ops: [i64; 3],
    read: i64,
    written: i64,
    _other: i64,
}

#[link(name = "ntdll")]
unsafe extern "system" {
    fn NtQuerySystemInformation(class: i32, out: *mut c_void, len: u32, need: *mut u32) -> i32;
}
#[link(name = "iphlpapi")]
unsafe extern "system" {
    fn GetExtendedTcpTable(out: *mut c_void, size: *mut u32, sort: i32, family: u32, class: i32, zero: u32) -> u32;
}

const TOO_SHORT: i32 = 0xC000_0004u32 as i32;

/// Строки «pid, родитель, время процессора в 100 нс, память, потоки, байтов с диска и на диск, запущен, сеанс, имя».
pub fn list() -> Option<Vec<u16>> {
    let mut words = 64 << 10; // по 8 байт: адреса внутри ответа выровнены
    for _ in 0..8 {
        let mut buf = vec![0u64; words];
        let mut need = 0;
        // SAFETY: буфер ровно такого размера, какой назван
        let code = unsafe { NtQuerySystemInformation(5, buf.as_mut_ptr().cast(), (words * 8) as u32, &mut need) };
        if code == TOO_SHORT {
            words = (need as usize / 8 + 8192).max(words * 2).min(8 << 20);
            continue;
        }
        if code < 0 { return None }
        let (base, end) = (buf.as_ptr().cast::<u8>(), words * 8);
        let (mut at, mut out) = (0usize, Vec::with_capacity(32 << 10));
        while at + size_of::<Info>() <= end {
            // SAFETY: запись целиком внутри буфера, Windows выравнивает записи на 8 байт
            let p = unsafe { &*base.add(at).cast::<Info>() };
            let pid = p.pid as usize;
            if pid != 0 {
                let nums = [pid as i64, p.parent as usize as i64, p.user + p.kernel, p.private, p.threads as i64, p.read.wrapping_add(p.written), p.created, p.session as i64];
                for n in nums {
                    out.extend(n.to_string().encode_utf16());
                    out.push(9);
                }
                let (from, len) = (p.name as usize, p.name_len as usize / 2);
                // имя лежит в этом же буфере; адрес проверяем, а не верим на слово
                if from >= base as usize && from % 2 == 0 && from + len * 2 <= base as usize + end {
                    // SAFETY: границы только что проверены
                    out.extend(unsafe { std::slice::from_raw_parts(p.name, len) }.iter().map(|&c| if c < 32 { 32 } else { c }));
                }
                out.push(10);
            }
            if p.next == 0 { return Some(out) }
            at += p.next as usize;
        }
        return Some(out);
    }
    None
}

/// Установленные соединения TCP: «pid, адрес, порт». Свой же компьютер (127.0.0.1) не считаем.
pub fn links() -> Vec<u16> {
    let mut out = Vec::new();
    for (family, row) in [(2u32, 6usize), (23, 14)] {
        let mut size = 32 << 10;
        for _ in 0..5 {
            let mut buf = vec![0u32; size as usize / 4 + 1];
            size = (buf.len() * 4) as u32;
            // SAFETY: размер буфера передан; 4 — «только соединения вместе с номером процесса»
            let code = unsafe { GetExtendedTcpTable(buf.as_mut_ptr().cast(), &mut size, 0, family, 4, 0) };
            if code == 122 { size += 8 << 10; continue }
            if code != 0 { break }
            let count = (buf[0] as usize).min((buf.len() - 1) / row);
            for r in buf[1..].chunks_exact(row).take(count) {
                let (state, addr, port, pid) = if family == 2 {
                    (r[0], std::net::IpAddr::from(r[3].to_ne_bytes()), r[4], r[5])
                } else {
                    let mut a = [0u8; 16];
                    for (i, w) in r[6..10].iter().enumerate() { a[i * 4..i * 4 + 4].copy_from_slice(&w.to_ne_bytes()) }
                    (r[12], std::net::IpAddr::from(a).to_canonical(), r[11], r[13])
                };
                if state != 5 || addr.is_loopback() || addr.is_unspecified() { continue }
                out.extend(format!("{pid}\t{addr}\t{}\n", u16::from_be(port as u16)).encode_utf16());
            }
            break;
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sees_itself() {
        let text = String::from_utf16(&list().unwrap()).unwrap();
        let me = std::process::id().to_string();
        let row: Vec<&str> = text.lines().find(|l| l.starts_with(&format!("{me}\t"))).unwrap().split('\t').collect();
        assert_eq!(row.len(), 9);
        assert!(row[8].ends_with(".exe"), "{}", row[8]);
        assert!(row[3].parse::<i64>().unwrap() > 100_000 && row[4].parse::<i64>().unwrap() > 0);
        assert!(text.lines().count() > 20);
    }

    #[test]
    fn link_is_listed_only_when_remote() {
        let server = std::net::TcpListener::bind("127.0.0.1:0").unwrap();
        let _c = std::net::TcpStream::connect(server.local_addr().unwrap()).unwrap();
        let text = String::from_utf16(&links()).unwrap();
        assert!(!text.contains("\t127.0.0.1\t"));
        assert!(text.lines().all(|l| l.split('\t').count() == 3));
    }

    #[test]
    #[ignore = "замер"]
    fn speed() {
        let t = std::time::Instant::now();
        for _ in 0..20 { list().unwrap(); }
        eprintln!("процессы {:?}", t.elapsed() / 20);
        let t = std::time::Instant::now();
        for _ in 0..20 { links(); }
        eprintln!("соединения {:?}", t.elapsed() / 20);
    }
}
