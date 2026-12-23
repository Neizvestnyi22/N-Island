//! Подбор текста песни: насколько найденная запись — та самая. Сравнивает названия и исполнителей без регистра, знаков и
//! надстрочных значков, «Земфира» и «Zemfira» считает одним именем.

#[link(name = "kernel32")]
unsafe extern "system" {
    fn FoldStringW(flags: u32, src: *const u16, n: i32, dst: *mut u16, cap: i32) -> i32;
}

/// «é» → «e» и отдельный значок. Таблица букв — своя у Windows, чтобы не возить её с собой.
fn split_marks(s: &str) -> String {
    const COMPOSITE: u32 = 0x40;
    let from: Vec<u16> = s.encode_utf16().take(2000).collect();
    let mut to = vec![0u16; from.len() * 4 + 8];
    // SAFETY: длины буферов переданы вместе с ними
    let n = unsafe { FoldStringW(COMPOSITE, from.as_ptr(), from.len() as i32, to.as_mut_ptr(), to.len() as i32) };
    if n <= 0 { return s.to_string(); }
    String::from_utf16_lossy(&to[..n as usize])
}

fn norm(s: &str) -> Vec<char> {
    let low: String = s.chars().flat_map(char::to_lowercase).map(|c| if c == 'ё' { 'е' } else { c }).collect();
    let plain = |c: char| c.is_ascii() || matches!(c, 'а'..='я') && c != 'й';
    let low = if low.chars().all(plain) { low } else { split_marks(&low) };
    low.chars().filter(|c| c.is_alphanumeric() && !matches!(*c, '\u{300}'..='\u{36f}')).collect()
}

const LAT: [&str; 32] = ["a", "b", "v", "g", "d", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "h", "ts", "ch", "sh", "sch", "", "y", "", "e", "yu", "ya"];

fn latin(s: &[char]) -> Vec<char> {
    let mut o: Vec<char> = Vec::with_capacity(s.len() + 8);
    // «х» и «kh» — одна буква, как и «j» с «y», «w» с «v»
    let mut put = |c: char| match c {
        'h' if o.last() == Some(&'k') => { o.pop(); o.push('h'); }
        'j' => o.push('y'),
        'w' => o.push('v'),
        'x' => o.extend(['k', 's']),
        _ => o.push(c),
    };
    for &c in s {
        match c {
            'а'..='я' => LAT[c as usize - 'а' as usize].chars().for_each(&mut put),
            'і' | 'ї' => put('i'),
            'є' => "ye".chars().for_each(&mut put),
            'ґ' => put('g'),
            _ => put(c),
        }
    }
    o
}

fn ratio(a: &[char], b: &[char]) -> f64 {
    let (a, b) = (&a[..a.len().min(64)], &b[..b.len().min(64)]);
    if a.is_empty() || b.is_empty() { return 0.0; }
    let mut row = [0usize; 65];
    for (j, r) in row.iter_mut().enumerate() { *r = j; }
    for (i, x) in a.iter().enumerate() {
        let mut diag = row[0];
        row[0] = i + 1;
        for (j, y) in b.iter().enumerate() {
            let up = row[j + 1];
            row[j + 1] = (row[j] + 1).min(up + 1).min(diag + (x != y) as usize);
            diag = up;
        }
    }
    1.0 - row[b.len()] as f64 / a.len().max(b.len()) as f64
}

fn inside(a: &[char], b: &[char]) -> bool { a.len() >= 4 && b.len() >= a.len() && b.windows(a.len()).any(|w| w == a) }

/// Название, готовое к сравнению.
struct Name { plain: Vec<char>, latin: Vec<char> }

impl Name {
    fn new(s: &str) -> Self { let plain = norm(s); Name { latin: latin(&plain), plain } }

    fn like(&self, b: &Name) -> f64 {
        let a = self;
        if a.plain.is_empty() || b.plain.is_empty() { return 0.0; }
        if a.plain == b.plain { return 1.0; }
        if a.latin == b.latin { return 0.97; }
        if inside(&a.plain, &b.plain) || inside(&b.plain, &a.plain) { return 0.88; }
        let same = |n: &Name| n.plain.iter().zip(&n.latin).all(|(x, y)| x == y) && n.plain.len() == n.latin.len();
        let l = ratio(&a.latin, &b.latin);
        if same(a) && same(b) { l } else { l.max(ratio(&a.plain, &b.plain)) }
    }
}

/// Похожесть двух названий, 0…1.
pub fn like(a: &str, b: &str) -> f64 { Name::new(a).like(&Name::new(b)) }

/// «A feat. B, C» → A, B, C.
fn people(s: &str) -> Vec<String> {
    let v: Vec<char> = s.chars().collect();
    let low: Vec<char> = v.iter().map(|c| c.to_lowercase().next().unwrap_or(*c)).collect();
    let letter = |i: usize| low.get(i).is_some_and(|c| c.is_alphanumeric() || *c == '_');
    let mut res = vec![String::new()];
    let mut i = 0;
    while i < v.len() {
        let mut skip = usize::from(matches!(v[i], ',' | '&' | '/' | ';'));
        if skip == 0 && letter(i) && (i == 0 || !letter(i - 1)) {
            let at = |w: &str| w.chars().enumerate().all(|(k, c)| low.get(i + k) == Some(&c));
            for (w, whole) in [("x", true), ("feat", false), ("ft", false), ("and", true), ("и", true)] {
                let n = w.chars().count();
                if at(w) && (!whole || !letter(i + n)) { skip = n + usize::from(!whole && low.get(i + n) == Some(&'.')); break; }
            }
        }
        if skip > 0 { res.push(String::new()); i += skip; } else { res.last_mut().unwrap().push(v[i]); i += 1; }
    }
    res.into_iter().map(|p| p.trim().to_string()).filter(|p| !p.is_empty()).collect()
}

fn artist(want: &str, got: &str) -> f64 {
    if want.trim().is_empty() { return 0.75; }
    if got.trim().is_empty() { return 0.4; }
    let names = |s: &str| { let mut v = vec![s.to_string()]; let p = people(s); if p.len() > 1 { v.extend(p); } v.iter().map(|x| Name::new(x)).collect::<Vec<_>>() };
    let (w, g) = (names(want), names(got));
    let mut best = w[0].like(&g[0]);
    let parts = |v: &'_ [Name]| -> std::ops::Range<usize> { usize::from(v.len() > 1)..v.len() };
    for x in &w[parts(&w)] { for y in &g[parts(&g)] { best = best.max(x.like(y)); if best == 1.0 { return best; } } }
    best
}

/// «Песня (Live) [HD]» → «Песня».
fn bare(s: &str) -> String {
    let mut out = String::new();
    let mut rest = s;
    while let Some(a) = rest.find(['(', '[']) {
        let Some(b) = rest[a..].find([')', ']']) else { break };
        out.push_str(rest[..a].trim_end());
        rest = &rest[a + b + 1..];
    }
    out + rest
}

/// Оценка находки 0…100 и подходят ли её отметки времени: у чужой длительности строчки разъехались бы.
pub fn score(want: (&str, &str), dur: f64, got: (&str, &str), got_dur: f64) -> (f64, bool) {
    let name = Name::new(want.0);
    let mut title = name.like(&Name::new(got.0));
    if title < 1.0 && got.0.contains(['(', '[']) { title = title.max(name.like(&Name::new(&bare(got.0)))); }
    if title < 0.6 { return (0.0, true); }
    let who = artist(want.1, got.1);
    if !want.1.trim().is_empty() && who < 0.45 { return (0.0, true); }
    let s = title * 55.0 + who * 30.0;
    if dur > 1.0 && got_dur > 1.0 {
        let d = (got_dur - dur).abs();
        if d > 10.0 { (s, false) } else { (s + 15.0 - d * 1.5, true) }
    } else { (s + 6.0, true) }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn names() {
        assert_eq!(like("Земфира", "Zemfira"), 0.97);
        assert_eq!(like("Beyoncé", "beyonce"), 1.0);
        assert_eq!(like("Йога", "йога!"), 1.0);
        assert!(like("Smells Like Teen Spirit", "Smels Like Teen Spirit") > 0.9);
        assert!(like("Кукушка", "Группа крови") < 0.5);
        assert_eq!(like("", "x"), 0.0);
        assert_eq!(people("A feat. B, C & D x E and F"), ["A", "B", "C", "D", "E", "F"]);
        assert_eq!(people("Xzibit"), ["Xzibit"]);
        assert_eq!(bare("Song (Live) [HD]"), "Song");
        assert_eq!(bare("Song (Live"), "Song (Live");
    }

    #[test]
    fn right_song_wins() {
        let want = ("Numb", "Linkin Park");
        let (a, sync) = score(want, 187.0, ("Numb", "Linkin Park"), 186.0);
        let (b, _) = score(want, 187.0, ("Numb (Cover)", "Someone Else"), 186.0);
        let (c, late) = score(want, 187.0, ("Numb", "Linkin Park"), 240.0);
        assert!(a > 95.0 && sync && b == 0.0 && c < a && !late, "{a} {b} {c}");
    }
}
