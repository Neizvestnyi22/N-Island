//! Поиск слов и энтропия в файле — для проверки программ. Один проход по байтам вместо двадцати по строке вдвое
//! длиннее файла.

/// Бит `i` — в `data` встретилось слово `i`. Слова через перевод строки, `~` в начале — без учёта регистра (латиница).
/// None — слов больше 64 или есть слишком короткое.
pub fn words(data: &[u8], list: &[u8]) -> Option<u64> {
    struct Word {
        text: Vec<u8>,
        any: bool,
    }
    let list: Vec<Word> = list
        .split(|&b| b == b'\n')
        .map(|w| match w.strip_prefix(b"~") {
            Some(w) => Word { text: w.to_ascii_lowercase(), any: true },
            None => Word { text: w.to_vec(), any: false },
        })
        .collect();
    if list.len() > 64 || list.iter().any(|w| w.text.len() < 2) {
        return None;
    }
    // какие пары первых двух байтов вообще бывают началом слова: почти все места в файле отсеиваются одной проверкой
    let mut pairs = vec![0u64; 1024];
    for w in &list {
        for a in forms(w.text[0], w.any) {
            for b in forms(w.text[1], w.any) {
                let k = (a as usize) << 8 | b as usize;
                pairs[k >> 6] |= 1 << (k & 63);
            }
        }
    }
    let all = if list.len() == 64 { u64::MAX } else { (1 << list.len()) - 1 };
    let mut found = 0u64;
    for (i, p) in data.windows(2).enumerate() {
        let k = (p[0] as usize) << 8 | p[1] as usize;
        if pairs[k >> 6] >> (k & 63) & 1 == 0 {
            continue;
        }
        for (n, w) in list.iter().enumerate() {
            if found >> n & 1 != 0 {
                continue;
            }
            let Some(s) = data.get(i..i + w.text.len()) else { continue };
            if if w.any { s.eq_ignore_ascii_case(&w.text) } else { s == w.text } {
                found |= 1 << n;
            }
        }
        if found == all {
            break;
        }
    }
    Some(found)
}

fn forms(b: u8, any: bool) -> [u8; 2] {
    if any { [b.to_ascii_lowercase(), b.to_ascii_uppercase()] } else { [b, b] }
}

/// Бит на байт: у обычного кода 5–6.5, у сжатого или зашифрованного почти 8.
pub fn entropy(data: &[u8]) -> f64 {
    if data.is_empty() {
        return 0.0;
    }
    // четыре счётчика вместо одного: подряд идущие одинаковые байты не ждут друг друга
    let mut f = [[0u32; 256]; 4];
    let mut it = data.chunks_exact(4);
    for c in &mut it {
        for j in 0..4 {
            f[j][c[j] as usize] += 1;
        }
    }
    for &b in it.remainder() {
        f[0][b as usize] += 1;
    }
    let n = data.len() as f64;
    (0..256)
        .map(|i| f.iter().map(|t| t[i] as f64).sum::<f64>() / n)
        .filter(|&p| p > 0.0)
        .map(|p| -p * p.log2())
        .sum()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn words_are_found_anywhere() {
        let list = b"WriteProcessMemory\n~vssadmin delete\nBitBlt";
        assert_eq!(words(b"", list), Some(0));
        assert_eq!(words(b"BitBlt", list), Some(4));
        assert_eq!(words(b"..bitblt..VSSadmin DELETE", list), Some(2));
        assert_eq!(words(b"WriteProcessMemor", list), Some(0));
        assert_eq!(words(b"\xffWWriteProcessMemory\0BitBBitBltvssadmin delete", list), Some(7));
        assert_eq!(words(b"abc", b"a"), None);
        let many = vec!["ab"; 65].join("\n");
        assert_eq!(words(b"abc", many.as_bytes()), None);
        assert_eq!(words(b"abc", &many.as_bytes()[3..]), Some(u64::MAX));
    }

    #[test]
    fn entropy_of_known_data() {
        assert_eq!(entropy(&[]), 0.0);
        assert_eq!(entropy(&[7; 1001]), 0.0);
        let all: Vec<u8> = (0..=255).cycle().take(256 * 9).collect();
        assert!((entropy(&all) - 8.0).abs() < 1e-9);
        assert!((entropy(&[1, 2, 1, 2, 1, 2]) - 1.0).abs() < 1e-9);
    }
}
